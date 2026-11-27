using System.Text.Json;

namespace NightRacer.Physics.Harness;

public sealed class MetricLimit
{
    public double? Min { get; init; }

    public double? Max { get; init; }
}

/// <summary>Limits for one scenario and one plugin: either metric ranges or a documented "not applicable".</summary>
public sealed class ScenarioLimits
{
    public Dictionary<string, MetricLimit> Metrics { get; init; } = new();

    public string? NotApplicable { get; init; }

    /// <summary>
    /// Documented, understood failure of this plugin against these limits (like xfail). The limits stay unchanged; a failing run is reported
    /// as "xfail" and does not raise the exit code, a passing run is reported as a failure (the annotation is stale).
    /// </summary>
    public string? ExpectedFailure { get; init; }
}

public sealed class RefusedInputException : Exception
{
    public RefusedInputException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Limits file (written down before the measured run): scenario -> plugin name (lower case) or "default" -> metric ranges.
/// Metrics that are not listed are informational. A metric that is listed but undefined (null) fails.
/// </summary>
public sealed class LimitsFile
{
    private readonly Dictionary<string, Dictionary<string, ScenarioLimits>> _scenarios = new();

    public static LimitsFile Parse(string json)
    {
        var file = new LimitsFile();
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("scenarios", out JsonElement scenarios) || scenarios.ValueKind != JsonValueKind.Object)
            {
                throw new RefusedInputException("limits: expected an object with a 'scenarios' member");
            }

            foreach (JsonProperty scenario in scenarios.EnumerateObject())
            {
                var perPlugin = new Dictionary<string, ScenarioLimits>();
                foreach (JsonProperty plugin in scenario.Value.EnumerateObject())
                {
                    perPlugin[plugin.Name.ToLowerInvariant()] = ParseLimits(scenario.Name, plugin);
                }

                file._scenarios[scenario.Name] = perPlugin;
            }
        }
        catch (JsonException ex)
        {
            throw new RefusedInputException("limits: invalid JSON: " + ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw new RefusedInputException("limits: unexpected structure: " + ex.Message);
        }

        return file;
    }

    public ScenarioLimits? Find(string scenario, string pluginName)
    {
        if (!_scenarios.TryGetValue(scenario, out Dictionary<string, ScenarioLimits>? perPlugin))
        {
            return null;
        }

        if (perPlugin.TryGetValue(pluginName.ToLowerInvariant(), out ScenarioLimits? exact))
        {
            return exact;
        }

        return perPlugin.TryGetValue("default", out ScenarioLimits? fallback) ? fallback : null;
    }

    private static ScenarioLimits ParseLimits(string scenario, JsonProperty plugin)
    {
        string where = $"limits[{scenario}][{plugin.Name}]";
        var metrics = new Dictionary<string, MetricLimit>();
        string? na = null;
        string? xfail = null;
        foreach (JsonProperty member in plugin.Value.EnumerateObject())
        {
            if (member.Name == "notApplicable")
            {
                na = member.Value.GetString();
            }
            else if (member.Name == "expectedFailure")
            {
                xfail = member.Value.GetString();
            }
            else if (member.Name == "metrics")
            {
                foreach (JsonProperty metric in member.Value.EnumerateObject())
                {
                    double? min = null, max = null;
                    foreach (JsonProperty bound in metric.Value.EnumerateObject())
                    {
                        if (bound.Name == "min")
                        {
                            min = bound.Value.GetDouble();
                        }
                        else if (bound.Name == "max")
                        {
                            max = bound.Value.GetDouble();
                        }
                        else
                        {
                            throw new RefusedInputException($"{where}.{metric.Name}: unknown member '{bound.Name}'");
                        }
                    }

                    if (min == null && max == null)
                    {
                        throw new RefusedInputException($"{where}.{metric.Name}: needs min and/or max");
                    }

                    metrics[metric.Name] = new MetricLimit { Min = min, Max = max };
                }
            }
            else
            {
                throw new RefusedInputException($"{where}: unknown member '{member.Name}'");
            }
        }

        return new ScenarioLimits { Metrics = metrics, NotApplicable = na, ExpectedFailure = xfail };
    }
}
