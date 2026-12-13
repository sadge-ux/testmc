using System.Text.RegularExpressions;
using GModToSboxConverter.Models;

namespace GModToSboxConverter.Services;

public static class VmtParser
{
    private static readonly Regex ShaderRegex = new(@"^\s*([A-Za-z0-9_]+)", RegexOptions.Compiled);
    private static readonly Regex ParameterRegex = new(
        "\"(?<key>\\$[^\\\"]+)\"\\s*\"(?<value>[^\\\"]*)\"",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static MaterialEntry Parse(string path, string addonRoot)
    {
        var text = File.ReadAllText(path);
        var shader = ShaderRegex.Match(text);
        var entry = new MaterialEntry
        {
            RelativePath = Path.GetRelativePath(addonRoot, path),
            Shader = shader.Success ? shader.Groups[1].Value : "Unknown"
        };

        foreach (Match match in ParameterRegex.Matches(text))
        {
            var key = match.Groups["key"].Value.Trim();
            var value = match.Groups["value"].Value.Trim();
            entry.Parameters[key] = value;

            if (key.Equals("$basetexture", StringComparison.OrdinalIgnoreCase)
                || key.Equals("$bumpmap", StringComparison.OrdinalIgnoreCase)
                || key.Equals("$normalmap", StringComparison.OrdinalIgnoreCase)
                || key.Equals("$detail", StringComparison.OrdinalIgnoreCase)
                || key.Equals("$envmapmask", StringComparison.OrdinalIgnoreCase))
            {
                entry.ReferencedTextures.Add(value);
            }
        }

        return entry;
    }
}
