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

    // studiohdr_t offsets for Source 1 MDL versions 44-48.
    // All indexes in the root header are relative to the beginning of the MDL file.
    private const int HeaderNumBones = 156;
    private const int HeaderBoneIndex = 160;
    private const int HeaderNumTextures = 204;
    private const int HeaderTextureIndex = 208;
    private const int HeaderNumSkinRefs = 220;
    private const int HeaderNumSkinFamilies = 224;
    private const int HeaderSkinIndex = 228;
    private const int HeaderNumBodyParts = 232;
    private const int HeaderBodyPartIndex = 236;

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
        var meshCount = WriteObjAndSmd(mdl, vtx, vertices, materials, skinMaterials, bones, outputDirectory, cancellationToken);
        WriteQc(outputDirectory, Path.GetFileNameWithoutExtension(mdlPath), bones);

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
            exportFormats = new[] { "Wavefront OBJ/MTL", "Studiomdl SMD reference mesh", "QC stub" },
            skinning = new { supported = true, format = "SMD per-vertex bone links", maxInfluences = 3 },
            skeleton = new { supported = true, boneCount = bones.Count, pose = "reference pose from MDL bone position/rotation fields" },
            limitations = new[]
            {
                "SMD zawiera szkielet referencyjny i wagi wierzchołków; model_idle.smd jest jedynie statyczną klatką referencyjną, a nie oryginalną animacją.",
                "Animacje, sekwencje, flexy, eyeballs, IK i fizyka .phy nie są konwertowane.",
                "Pozycje kości są eksportowane z bazowych pól MDL; nietypowe procedury kości mogą wymagać dodatkowego przeliczenia.",
                "Eksport obejmuje geometrię LOD 0; materiały są nazwami referencyjnymi, bez automatycznego konwertowania VMT do VMAT.",
                "SMD/QC wymagają testu w docelowym pipeline s&box; QC jest plikiem pomocniczym dla narzędzi Source, nie importerem s&box."
            }
        };
        File.WriteAllText(Path.Combine(outputDirectory, "model-info.json"),
            JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true }));
        return new NativeDecompileResult(modelName, version, checksum, vertices.Count, meshCount,
            Path.Combine(outputDirectory, "model.obj"), Path.Combine(outputDirectory, "model-info.json"),
            Path.Combine(outputDirectory, "model.smd"), Path.Combine(outputDirectory, "model.qc"));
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
            var vertexStart = start + i * 48;
            var p = vertexStart + 16;
            var boneCount = Math.Clamp(data[vertexStart + 15], (byte)0, (byte)3);
            output.Add(new Vertex(F32(data, p), F32(data, p + 4), F32(data, p + 8),
                F32(data, p + 12), F32(data, p + 16), F32(data, p + 20),
                F32(data, p + 24), F32(data, p + 28),
                F32(data, vertexStart), F32(data, vertexStart + 4), F32(data, vertexStart + 8),
                data[vertexStart + 12], data[vertexStart + 13], data[vertexStart + 14], boneCount));
        }
    }

    private static int WriteObjAndSmd(byte[] mdl, byte[] vtx, List<Vertex> vvd, List<string> materials,
        List<int> skinMaterials, List<BoneInfo> bones, string output, CancellationToken token)
    {
        var bodyCount = I32(mdl, HeaderNumBodyParts);
        var bodyIndex = I32(mdl, HeaderBodyPartIndex);
        ValidateCountAndOffset(mdl, bodyCount, bodyIndex, 16, "bodyparts");
        var obj = new StringBuilder();
        var mtl = new StringBuilder("# Generated by GModToSboxConverter native Source reader\n");
        var smd = CreateSmdHeader(bones);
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
                        var groupVertices = new Vertex[groupVertCount];
                        for (var gv = 0; gv < groupVertCount; gv++)
                        {
                            var entry = Relative(vtx, group, groupVertOffset + gv * 9, 9);
                            var originalMeshVertex = U16(vtx, entry + 4);
                            var vertexIndex = checked(modelVertexBase + meshVertexOffset + originalMeshVertex);
                            if ((uint)vertexIndex >= (uint)vvd.Count) throw new InvalidDataException("VTX wskazuje poza pulę wierzchołków VVD.");
                            var vertex = vvd[vertexIndex];
                            groupVertices[gv] = vertex;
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
                            var localIndices = new int[nIndices];
                            for (var k = 0; k < nIndices; k++)
                            {
                                var idx = U16(vtx, Relative(vtx, group, indexOffset + (stripIndexOffset + k) * 2, 2));
                                if (idx >= remap.Length) throw new InvalidDataException("Indeks VTX poza stripgroup.");
                                indices[k] = remap[idx];
                                localIndices[k] = idx;
                            }
                            if ((flags & 0x1) != 0)
                            {
                                for (var k = 0; k + 2 < indices.Length; k += 3)
                                {
                                    AppendFace(obj, indices[k], indices[k + 1], indices[k + 2]);
                                    AppendSmdTriangle(smd, materialName, groupVertices[localIndices[k]], groupVertices[localIndices[k + 1]], groupVertices[localIndices[k + 2]], bones.Count);
                                }
                            }
                            else if ((flags & 0x2) != 0)
                            {
                                for (var k = 0; k + 2 < indices.Length; k++)
                                {
                                    var a = indices[k];
                                    var bb = indices[k + 1];
                                    var c = indices[k + 2];
                                    if (a == bb || bb == c || a == c) continue;
                                    if ((k & 1) == 0)
                                    {
                                        AppendFace(obj, a, bb, c);
                                        AppendSmdTriangle(smd, materialName, groupVertices[localIndices[k]], groupVertices[localIndices[k + 1]], groupVertices[localIndices[k + 2]], bones.Count);
                                    }
                                    else
                                    {
                                        AppendFace(obj, bb, a, c);
                                        AppendSmdTriangle(smd, materialName, groupVertices[localIndices[k + 1]], groupVertices[localIndices[k]], groupVertices[localIndices[k + 2]], bones.Count);
                                    }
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
        smd.AppendLine("end");
        File.WriteAllText(Path.Combine(output, "model.smd"), smd.ToString(), Encoding.UTF8);
        return exportedMeshes;
    }

    private static List<int> ReadSkinMaterials(byte[] mdl)
    {
        // The skin table is short[numskinfamilies][numskinref].
        // Mesh material values address a column (skin reference); export currently uses family 0.
        var columns = I32(mdl, HeaderNumSkinRefs);
        var families = I32(mdl, HeaderNumSkinFamilies);
        var offset = I32(mdl, HeaderSkinIndex);

        if (columns == 0 && families == 0) return new List<int>();
        if (columns <= 0 || families <= 0)
            throw new InvalidDataException($"Niekompletna tabela skinów MDL: numskinref={columns}, numskinfamilies={families}, skinindex={offset}.");
        if (columns > 4096 || families > 4096)
            throw new InvalidDataException($"Nieprawidłowe wymiary tabeli skinów MDL: {columns} x {families}.");
        if (offset <= 0)
            throw new InvalidDataException($"Tabela skinów MDL ma {columns} kolumn i {families} rodzin, ale skinindex jest pusty.");

        var tableBytes = checked(columns * families * sizeof(short));
        CheckRange(mdl, offset, tableBytes);
        var result = new List<int>(columns);
        for (var i = 0; i < columns; i++)
            result.Add(BinaryPrimitives.ReadInt16LittleEndian(mdl.AsSpan(offset + i * sizeof(short), sizeof(short))));
        return result;
    }

    private static List<string> ReadMaterials(byte[] mdl)
    {
        var count = I32(mdl, HeaderNumTextures);
        var offset = I32(mdl, HeaderTextureIndex);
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
        var count = I32(mdl, HeaderNumBones);
        var offset = I32(mdl, HeaderBoneIndex);
        ValidateCountAndOffset(mdl, count, offset, 216, "bones");
        var result = new List<BoneInfo>(count);
        for (var i = 0; i < count; i++)
        {
            var item = offset + i * 216;
            var nameOffset = I32(mdl, item);
            result.Add(new BoneInfo(i, nameOffset > 0 ? ReadRelativeString(mdl, item, nameOffset) : $"bone_{i}", I32(mdl, item + 4),
                F32(mdl, item + 32), F32(mdl, item + 36), F32(mdl, item + 40),
                F32(mdl, item + 60), F32(mdl, item + 64), F32(mdl, item + 68)));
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

    private static StringBuilder CreateSmdHeader(List<BoneInfo> bones)
    {
        var smd = new StringBuilder("version 1\nnodes\n");
        foreach (var bone in bones)
            smd.AppendLine($"{bone.Index} \"{bone.Name.Replace("\"", "_")}\" {((uint)bone.Parent < (uint)bones.Count ? bone.Parent : -1)}");
        smd.AppendLine("end\nskeleton\ntime 0");
        foreach (var bone in bones)
            smd.AppendLine(FormattableString.Invariant($"{bone.Index} {bone.X:R} {bone.Y:R} {bone.Z:R} {bone.RX:R} {bone.RY:R} {bone.RZ:R}"));
        smd.AppendLine("end\ntriangles");
        return smd;
    }

    private static void AppendSmdTriangle(StringBuilder smd, string material, Vertex a, Vertex b, Vertex c, int boneCount)
    {
        smd.AppendLine(material);
        AppendSmdVertex(smd, a, boneCount);
        AppendSmdVertex(smd, b, boneCount);
        AppendSmdVertex(smd, c, boneCount);
    }

    private static void AppendSmdVertex(StringBuilder smd, Vertex v, int boneCount)
    {
        var influences = new List<(int Bone, float Weight)>(3);
        if (v.BoneCount > 0)
        {
            AddInfluence(influences, v.B0, v.W0, boneCount);
            if (v.BoneCount > 1) AddInfluence(influences, v.B1, v.W1, boneCount);
            if (v.BoneCount > 2) AddInfluence(influences, v.B2, v.W2, boneCount);
        }
        if (influences.Count == 0) influences.Add((0, 1f));
        var total = influences.Sum(x => x.Weight);
        if (total <= 0.00001f) { influences.Clear(); influences.Add((0, 1f)); total = 1f; }
        smd.Append(FormattableString.Invariant($"{influences[0].Bone} {v.X:R} {v.Y:R} {v.Z:R} {v.NX:R} {v.NY:R} {v.NZ:R} {v.U:R} {1f-v.V:R} {influences.Count}"));
        foreach (var influence in influences)
            smd.Append(FormattableString.Invariant($" {influence.Bone} {influence.Weight / total:R}"));
        smd.AppendLine();
    }

    private static void AddInfluence(List<(int Bone, float Weight)> list, int bone, float weight, int boneCount)
    {
        if (bone >= 0 && bone < boneCount && float.IsFinite(weight) && weight > 0)
            list.Add((bone, weight));
    }

    private static void WriteQc(string output, string modelName, List<BoneInfo> bones)
    {
        var safe = SafeToken(modelName);
        var qc = new StringBuilder();
        qc.AppendLine($"$modelname \"{safe}.mdl\"");
        qc.AppendLine($"$body \"body\" \"model.smd\"");
        qc.AppendLine("$surfaceprop \"default\"");
        qc.AppendLine("$sequence \"idle\" \"model_idle.smd\" fps 1");
        File.WriteAllText(Path.Combine(output, "model.qc"), qc.ToString(), Encoding.UTF8);

        var animation = new StringBuilder("version 1\nnodes\n");
        foreach (var bone in bones)
            animation.AppendLine($"{bone.Index} \"{bone.Name.Replace("\"", "_")}\" {((uint)bone.Parent < (uint)bones.Count ? bone.Parent : -1)}");
        animation.AppendLine("end\nskeleton\ntime 0");
        foreach (var bone in bones)
            animation.AppendLine(FormattableString.Invariant($"{bone.Index} {bone.X:R} {bone.Y:R} {bone.Z:R} {bone.RX:R} {bone.RY:R} {bone.RZ:R}"));
        animation.AppendLine("end");
        File.WriteAllText(Path.Combine(output, "model_idle.smd"), animation.ToString(), Encoding.UTF8);
    }

    private sealed record Vertex(float X, float Y, float Z, float NX, float NY, float NZ, float U, float V,
        float W0, float W1, float W2, int B0, int B1, int B2, int BoneCount);
    public sealed record BoneInfo(int Index, string Name, int Parent, float X, float Y, float Z, float RX, float RY, float RZ);
}

public sealed record NativeDecompileResult(string ModelName, int MdlVersion, int Checksum,
    int VertexCount, int MeshCount, string ObjPath, string InfoPath, string SmdPath, string QcPath);
