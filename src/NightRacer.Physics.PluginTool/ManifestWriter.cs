using System.Globalization;
using System.Text;
using NightRacer.Physics;

namespace NightRacer.Physics.PluginTool;

/// <summary>Writes plugin.json (schemas/plugin/v1) text. Pure; the validator decides whether the result is acceptable.</summary>
public static class ManifestWriter
{
    public static string Write(string id, string name, string version, ApiVersion api, string entryAssembly, string entryType, string sha256,
                               PhysicsCapabilities caps, string? config)
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append("  \"schemaVersion\": 1,\n");
        sb.Append("  \"id\": ").Append(Q(id)).Append(",\n");
        sb.Append("  \"name\": ").Append(Q(name)).Append(",\n");
        sb.Append("  \"version\": ").Append(Q(version)).Append(",\n");
        sb.Append("  \"apiVersion\": ").Append(Q(api.Major.ToString(CultureInfo.InvariantCulture) + "." + api.Minor.ToString(CultureInfo.InvariantCulture))).Append(",\n");
        sb.Append("  \"entry\": { \"assembly\": ").Append(Q(entryAssembly)).Append(", \"type\": ").Append(Q(entryType)).Append(" },\n");
        sb.Append("  \"sha256\": ").Append(Q(sha256)).Append(",\n");
        sb.Append("  \"capabilities\": [").Append(string.Join(", ", CapabilityNames(caps).Select(Q))).Append(']');
        if (config != null)
        {
            sb.Append(",\n  \"config\": ").Append(Q(config));
        }

        sb.Append("\n}\n");
        return sb.ToString();
    }

    public static IEnumerable<string> CapabilityNames(PhysicsCapabilities caps)
    {
        foreach (PhysicsCapabilities c in Enum.GetValues<PhysicsCapabilities>())
        {
            if (c != PhysicsCapabilities.None && (caps & c) == c)
            {
                yield return c.ToString();
            }
        }
    }

    static string Q(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                default:
                    if (c < ' ')
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        return sb.Append('"').ToString();
    }
}
