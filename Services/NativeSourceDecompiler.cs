using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace GModToSboxConverter.Services;

/// <summary>
/// First-party reader for the common Source 1 studio model file set.
/// It reads MDL metadata, VVD vertex pools and VTX strip indices, then writes OBJ/MTL.
/// It deliberately does not claim to preserve animation, flexes or skinning weights.
/// </summary>
public sealed class NativeSourceDecompiler
{
    private const int MaxCollectionCount = 1_000_000;

    public Task<NativeDecompileResult> DecompileAsync(string mdlPath, string outputDirectory,
        CancellationToken cancellationToken = default)
        => Task.Run(() => Decompile(mdlPath, outputDirectory, cancellationToken), cancellationToken);

    public NativeDecompileResult Decompile(string mdlPath, string outputDirectory,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(mdlPath)) throw new FileNotFoundException("Nie znaleziono pliku MDL.", mdlPath);
        Directory.CreateDirectory(outputDirectory);
        var mdl = File.ReadAllBytes(mdlPath);
        if (mdl.Length < 408 || Encoding.ASCII.GetString(mdl, 0, 4) != "IDST")
            throw new InvalidDataException("To nie jest poprawny plik Source MDL (brak sygnatury IDST).");

        var version = I32(mdl, 4);
        if (version < 44 || version > 48)
            throw new NotSupportedException($"Wersja MDL {version} nie jest jeszcze obsługiwana przez natywny czytnik. Obsługiwany zakres: 44–48.");
        var checksum = I32(mdl, 8);
        var modelName = FixedString(mdl, 12, 64);
        var headerLength = I32(mdl, 76);
        if (headerLength > 0 && headerLength > mdl.Length)
            throw new InvalidDataException("Nagłówek MDL deklaruje rozmiar większy niż plik.");

        var basePath = Path.Combine(Path.GetDirectoryName(mdlPath)!, Path.GetFileNameWithoutExtension(mdlPath));
        var vvdPath = basePath + ".vvd";
        var vtxPath = FindVtx(basePath);
        if (!File.Exists(vvdPath)) throw new FileNotFoundException("Brakuje pliku .vvd obok MDL. MDL nie zawiera pozycji wierzchołków.", vvdPath);
        if (vtxPath is null) throw new FileNotFoundException("Brakuje pliku .vtx (.dx90.vtx, .dx80.vtx, .sw.vtx lub .vtx) obok MDL.");

        var vvd = File.ReadAllBytes(vvdPath);
        var vtx = File.ReadAllBytes(vtxPath);
        ValidateVvd(vvd, checksum);
        ValidateVtx(vtx, checksum);

        var bones = ReadBones(mdl);
        var materials = ReadMaterials(mdl);
        var vertices = ReadVvdVertices(vvd, cancellationToken);
        var skinMaterials = ReadSkinMaterials(mdl);
        var meshCount = WriteObj(mdl, vtx, vertices, materials, skinMaterials, outputDirectory, cancellationToken);

        var info = new
        {
            format = "Source 1 Studio Model",
            model = modelName,
            mdlVersion = version,
            checksum = $"0x{unchecked((uint)checksum):X8}",
            bones = bones,
            materials = materials,
            sourceFiles = new[] { Path.GetFileName(mdlPath), Path.GetFileName(vvdPath), Path.GetFileName(vtxPath) },
            exportedVertices = vertices.Count,
            exportedMeshes = meshCount,
            exportFormat = "Wavefront OBJ",
            limitations = new[]
            {
                "OBJ nie przechowuje szkieletu ani wag skinningu; kości zapisano informacyjnie w model-info.json.",
                "Animacje, sekwencje, flexy, eyeballs, IK i fizyka .phy nie są konwertowane.",
                "Obsługa jest wstępna i wymaga testów na różnych wersjach MDL/VTX oraz modelach z wieloma LOD.",
                "Eksport obejmuje geometrię LOD 0; materiały są nazwami referencyjnymi w MTL, bez automatycznego konwertowania VMT do VMAT."
            }
        };
        File.WriteAllText(Path.Combine(outputDirectory, "model-info.json"),
            JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true }));
        return new NativeDecompileResult(modelName, version, checksum, vertices.Count, meshCount,
            Path.Combine(outputDirectory, "model.obj"), Path.Combine(outputDirectory, "model-info.json"));
    }

    private static string? FindVtx(string basePath)
    {
        foreach (var suffix in new[] { ".dx90.vtx", ".dx80.vtx", ".sw.vtx", ".vtx" })
        {
            var candidate = basePath + suffix;
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static void ValidateVvd(byte[] data, int checksum)
    {
        if (data.Length < 64 || Encoding.ASCII.GetString(data, 0, 4) != "IDSV")
            throw new InvalidDataException("Niepoprawny plik VVD (brak IDSV).");
        if (I32(data, 8) != checksum) throw new InvalidDataException("Checksum VVD nie pasuje do MDL.");
        if (I32(data, 4) != 4) throw new NotSupportedException($"Nieobsługiwana wersja VVD: {I32(data, 4)}.");
    }

    private static void ValidateVtx(byte[] data, int checksum)
    {
        if (data.Length < 36) throw new InvalidDataException("Plik VTX jest za krótki.");
        if (I32(data, 16) != checksum) throw new InvalidDataException("Checksum VTX nie pasuje do MDL.");
        if (I32(data, 0) != 7) throw new NotSupportedException($"Nieobsługiwana wersja VTX: {I32(data, 0)}.");
    }

    private static List<Vertex> ReadVvdVertices(byte[] data, CancellationToken token)
    {
        var count = I32(data, 16); // LOD 0 vertex count
        var fixupCount = I32(data, 48);
        var fixupOffset = I32(data, 52);
        var vertexOffset = I32(data, 56);
        return ReadVvdVerticesCore(data, count, fixupCount, fixupOffset, vertexOffset, token);
    }

    private static List<Vertex> ReadVvdVerticesCore(byte[] data, int count, int fixupCount,
        int fixupOffset, int vertexOffset, CancellationToken token)
    {
        if (count < 0 || count > MaxCollectionCount) throw new InvalidDataException("Nieprawidłowa liczba wierzchołków VVD.");
        if (vertexOffset <= 0) throw new InvalidDataException("VVD nie zawiera puli wierzchołków.");
        var result = new List<Vertex>(count);
        if (fixupCount > 0)
        {
            CheckRange(data, fixupOffset, checked(fixupCount * 12));
            for (var i = 0; i < fixupCount; i++)
            {
                token.ThrowIfCancellationRequested();
                var f = fixupOffset + i * 12;
                var source = I32(data, f + 4);
                var number = I32(data, f + 8);
                AddVertexRun(data, vertexOffset, source, number, result);
            }
        }
        else AddVertexRun(data, vertexOffset, 0, count, result);
        if (result.Count != count) throw new InvalidDataException($"Fixupy VVD dały {result.Count} wierzchołków, oczekiwano {count} dla LOD 0.");
        return result;
    }

    private static void AddVertexRun(byte[] data, int vertexOffset, int source, int count, List<Vertex> output)
    {
        if (source < 0 || count < 0 || count > MaxCollectionCount) throw new InvalidDataException("Nieprawidłowy fixup VVD.");
        var start = checked(vertexOffset + source * 48);
        CheckRange(data, start, checked(count * 48));
        for (var i = 0; i < count; i++)
        {
            var p = start + i * 48 + 16;
            output.Add(new Vertex(F32(data, p), F32(data, p + 4), F32(data, p + 8),
                F32(data, p + 12), F32(data, p + 16), F32(data, p + 20),
                F32(data, p + 24), F32(data, p + 28)));
        }
    }

    private static int WriteObj(byte[] mdl, byte[] vtx, List<Vertex> vvd, List<string> materials,
        List<int> skinMaterials, string output, CancellationToken token)
    {
        var bodyCount = I32(mdl, 228);
        var bodyIndex = I32(mdl, 232);
        ValidateCountAndOffset(mdl, bodyCount, bodyIndex, 16, "bodyparts");
        var obj = new StringBuilder();
        var mtl = new StringBuilder("# Generated by GModToSboxConverter native Source reader\n");
        var globalVertex = 1;
        var exportedMeshes = 0;
        var mtlNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var vtxBodyCount = I32(vtx, 28);
        var vtxBodyOffset = I32(vtx, 32);
        if (vtxBodyCount != bodyCount) throw new InvalidDataException("Liczba bodypartów w MDL i VTX jest różna.");

        for (var b = 0; b < bodyCount; b++)
        {
            token.ThrowIfCancellationRequested();
            var bp = bodyIndex + b * 16;
            var modelCount = I32(mdl, bp + 4);
            var modelOffset = I32(mdl, bp + 12);
            if (modelCount < 0 || modelCount > 4096) throw new InvalidDataException("Nieprawidłowa liczba modeli w bodyparcie.");
            var vbp = Relative(vtx, vtxBodyOffset, b * 8, 8);
            var vModelCount = I32(vtx, vbp);
            var vModelOffset = I32(vtx, vbp + 4);
            if (vModelCount != modelCount) throw new InvalidDataException("Liczba modeli bodypartu MDL i VTX jest różna.");

            for (var m = 0; m < modelCount; m++)
            {
                var model = Relative(mdl, bp, modelOffset + m * 176, 176);
                var modelName = FixedString(mdl, model, 64);
                var meshCount = I32(mdl, model + 72);
                var meshOffset = I32(mdl, model + 76);
                if (meshCount < 0 || meshCount > 65536) throw new InvalidDataException("Nieprawidłowa liczba meshów w modelu.");
                var modelVertexBaseBytes = I32(mdl, model + 84);
                if (modelVertexBaseBytes < 0 || modelVertexBaseBytes % 48 != 0)
                    throw new InvalidDataException("Nieprawidłowy byte-offset vertexindex w MDL.");
                var modelVertexBase = modelVertexBaseBytes / 48;
                var vModel = Relative(vtx, vbp, vModelOffset + m * 8, 8);
                var lodCount = I32(vtx, vModel);
                var lodOffset = I32(vtx, vModel + 4);
                if (lodCount <= 0) continue;
                var lod = Relative(vtx, vModel, lodOffset, 12);
                var vMeshCount = I32(vtx, lod);
                var vMeshOffset = I32(vtx, lod + 4);
                if (vMeshCount != meshCount) throw new InvalidDataException("Liczba meshów MDL i VTX jest różna.");

                for (var meshIndex = 0; meshIndex < meshCount; meshIndex++)
                {
                    token.ThrowIfCancellationRequested();
                    var mesh = Relative(mdl, model, meshOffset + meshIndex * 116, 116);
                    var materialIndex = I32(mdl, mesh);
                    var meshVertexOffset = I32(mdl, mesh + 12);
                    var vMesh = Relative(vtx, lod, vMeshOffset + meshIndex * 9, 9);
                    var groupCount = I32(vtx, vMesh);
                    var groupOffset = I32(vtx, vMesh + 4);
                    if (groupCount < 0 || groupCount > 65536) throw new InvalidDataException("Nieprawidłowa liczba stripgroupów.");
                    var textureIndex = materialIndex >= 0 && materialIndex < skinMaterials.Count ? skinMaterials[materialIndex] : -1;
                    var materialName = textureIndex >= 0 && textureIndex < materials.Count
                        ? SafeToken(materials[textureIndex]) : $"material_{materialIndex}";
                    if (mtlNames.Add(materialName)) mtl.AppendLine($"newmtl {materialName}\nKd 0.8 0.8 0.8\n");
                    obj.AppendLine($"o {SafeToken(modelName)}_mesh{meshIndex}");
                    obj.AppendLine($"g {SafeToken(modelName)}_mesh{meshIndex}");
                    obj.AppendLine($"usemtl {materialName}");

                    for (var g = 0; g < groupCount; g++)
                    {
                        var group = Relative(vtx, vMesh, groupOffset + g * 25, 25);
                        var groupVertCount = I32(vtx, group);
                        var groupVertOffset = I32(vtx, group + 4);
                        var indexCount = I32(vtx, group + 8);
                        var indexOffset = I32(vtx, group + 12);
                        var stripCount = I32(vtx, group + 16);
                        var stripOffset = I32(vtx, group + 20);
                        if (stripCount < 0 || stripCount > MaxCollectionCount || groupVertCount < 0 || groupVertCount > MaxCollectionCount || indexCount < 0 || indexCount > MaxCollectionCount)
                            throw new InvalidDataException("Nieprawidłowy rozmiar stripgroup VTX.");
                        var remap = new int[groupVertCount];
                        for (var gv = 0; gv < groupVertCount; gv++)
                        {
                            var entry = Relative(vtx, group, groupVertOffset + gv * 9, 9);
                            var originalMeshVertex = U16(vtx, entry + 4);
                            var vertexIndex = checked(modelVertexBase + meshVertexOffset + originalMeshVertex);
                            if ((uint)vertexIndex >= (uint)vvd.Count) throw new InvalidDataException("VTX wskazuje poza pulę wierzchołków VVD.");
                            var vertex = vvd[vertexIndex];
                            obj.AppendLine(FormattableString.Invariant($"v {vertex.X:R} {vertex.Y:R} {vertex.Z:R}"));
                            obj.AppendLine(FormattableString.Invariant($"vt {vertex.U:R} {1f - vertex.V:R}"));
                            obj.AppendLine(FormattableString.Invariant($"vn {vertex.NX:R} {vertex.NY:R} {vertex.NZ:R}"));
                            remap[gv] = globalVertex;
                            globalVertex++;
                        }

                        for (var s = 0; s < stripCount; s++)
                        {
                            var strip = Relative(vtx, group, stripOffset + s * 27, 27);
                            var nIndices = I32(vtx, strip);
                            var stripIndexOffset = I32(vtx, strip + 4);
                            var flags = vtx[strip + 18];
                            if (nIndices < 0 || nIndices > indexCount || stripIndexOffset < 0 || stripIndexOffset > indexCount - nIndices)
                                throw new InvalidDataException("Nieprawidłowy zakres indeksów stripu.");
                            var indices = new int[nIndices];
                            for (var k = 0; k < nIndices; k++)
                            {
                                var idx = U16(vtx, Relative(vtx, group, indexOffset + (stripIndexOffset + k) * 2, 2));
                                if (idx >= remap.Length) throw new InvalidDataException("Indeks VTX poza stripgroup.");
                                indices[k] = remap[idx];
                            }
                            if ((flags & 0x1) != 0)
                            {
                                for (var k = 0; k + 2 < indices.Length; k += 3)
                                    AppendFace(obj, indices[k], indices[k + 1], indices[k + 2]);
                            }
                            else if ((flags & 0x2) != 0)
                            {
                                for (var k = 0; k + 2 < indices.Length; k++)
                                {
                                    var a = indices[k];
                                    var bb = indices[k + 1];
                                    var c = indices[k + 2];
                                    if (a == bb || bb == c || a == c) continue;
                                    if ((k & 1) == 0) AppendFace(obj, a, bb, c); else AppendFace(obj, bb, a, c);
                                }
                            }
                        }
                    }
                    exportedMeshes++;
                }
            }
        }
        if (exportedMeshes == 0) throw new InvalidDataException("Nie znaleziono geometrii do eksportu. Model może być animacyjny albo używać nieobsługiwanego układu VTX.");
        obj.Insert(0, $"mtllib model.mtl\n# Source model export\n");
        File.WriteAllText(Path.Combine(output, "model.obj"), obj.ToString(), Encoding.UTF8);
        File.WriteAllText(Path.Combine(output, "model.mtl"), mtl.ToString(), Encoding.UTF8);
        return exportedMeshes;
    }

    private static List<int> ReadSkinMaterials(byte[] mdl)
    {
        var columns = I32(mdl, 216);
        var families = I32(mdl, 220);
        var offset = I32(mdl, 224);
        if (columns <= 0 || families <= 0) return new List<int>();
        if (columns > 4096 || families > 4096) throw new InvalidDataException("Nieprawidłowa tabela skinów MDL.");
        CheckRange(mdl, offset, checked(columns * families * 2));
        var result = new List<int>(columns);
        for (var i = 0; i < columns; i++) result.Add(BinaryPrimitives.ReadInt16LittleEndian(mdl.AsSpan(offset + i * 2, 2)));
        return result;
    }

    private static List<string> ReadMaterials(byte[] mdl)
    {
        var count = I32(mdl, 200);
        var offset = I32(mdl, 204);
        ValidateCountAndOffset(mdl, count, offset, 64, "materials");
        var result = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var item = offset + i * 64;
            var nameOffset = I32(mdl, item);
            result.Add(nameOffset > 0 ? ReadRelativeString(mdl, item, nameOffset) : $"material_{i}");
        }
        return result;
    }

    private static List<BoneInfo> ReadBones(byte[] mdl)
    {
        var count = I32(mdl, 152);
        var offset = I32(mdl, 156);
        ValidateCountAndOffset(mdl, count, offset, 216, "bones");
        var result = new List<BoneInfo>(count);
        for (var i = 0; i < count; i++)
        {
            var item = offset + i * 216;
            var nameOffset = I32(mdl, item);
            result.Add(new BoneInfo(i, nameOffset > 0 ? ReadRelativeString(mdl, item, nameOffset) : $"bone_{i}", I32(mdl, item + 4)));
        }
        return result;
    }

    private static string ReadRelativeString(byte[] data, int structure, int relativeOffset)
    {
        var start = checked(structure + relativeOffset);
        if (start < 0 || start >= data.Length) return string.Empty;
        var end = start;
        while (end < data.Length && data[end] != 0 && end - start < 4096) end++;
        return Encoding.UTF8.GetString(data, start, end - start);
    }

    private static void AppendFace(StringBuilder obj, int a, int b, int c)
    {
        obj.AppendLine($"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}");
    }

    private static int Relative(byte[] data, int parent, int relative, int size)
    {
        var absolute = checked(parent + relative);
        CheckRange(data, absolute, size);
        return absolute;
    }

    private static void ValidateCountAndOffset(byte[] data, int count, int offset, int itemSize, string label)
    {
        if (count < 0 || count > MaxCollectionCount) throw new InvalidDataException($"Nieprawidłowa liczba {label}.");
        if (count == 0) return;
        if (offset <= 0) throw new InvalidDataException($"Brak offsetu {label} w MDL.");
        CheckRange(data, offset, checked(count * itemSize));
    }

    private static void CheckRange(byte[] data, int offset, int size)
    {
        if (offset < 0 || size < 0 || offset > data.Length - size)
            throw new InvalidDataException("Plik modelu zawiera offset poza zakresem lub uszkodzone dane.");
    }

    private static int I32(byte[] d, int o) { CheckRange(d, o, 4); return BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o, 4)); }
    private static ushort U16(byte[] d, int o) { CheckRange(d, o, 2); return BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o, 2)); }
    private static float F32(byte[] d, int o) => BitConverter.Int32BitsToSingle(I32(d, o));
    private static string FixedString(byte[] d, int o, int n)
    {
        CheckRange(d, o, n);
        var span = d.AsSpan(o, n);
        var end = span.IndexOf((byte)0);
        if (end < 0) end = n;
        return Encoding.UTF8.GetString(span[..end]);
    }
    private static string SafeToken(string value)
    {
        var cleaned = new string(value.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_').ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "unnamed" : cleaned;
    }

    private sealed record Vertex(float X, float Y, float Z, float NX, float NY, float NZ, float U, float V);
    public sealed record BoneInfo(int Index, string Name, int Parent);
}

public sealed record NativeDecompileResult(string ModelName, int MdlVersion, int Checksum,
    int VertexCount, int MeshCount, string ObjPath, string InfoPath);
