using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NightRacer.Physics.Harness;

/// <summary>Loading of the user-supplied files: vehicle/config JSON (strict, same options as the SDK tests) and the plugin DLL.</summary>
public static class Inputs
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IncludeFields = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Sha256File(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    public static T LoadJson<T>(string path, string what)
    {
        if (!File.Exists(path))
        {
            throw new RefusedInputException($"{what}: file not found: {path}");
        }

        try
        {
            T? value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions);
            return value ?? throw new RefusedInputException($"{what}: file is empty or null: {path}");
        }
        catch (JsonException ex)
        {
            throw new RefusedInputException($"{what}: invalid JSON in {path}: {ex.Message}");
        }
    }

    public static VehicleSpec LoadVehicle(string path)
    {
        var spec = LoadJson<VehicleSpec>(path, "vehicle");
        if (!spec.Validate(out string reason))
        {
            throw new RefusedInputException("vehicle: " + reason);
        }

        return spec;
    }

    public static PhysicsConfig LoadConfig(string? path)
    {
        if (path == null)
        {
            return new PhysicsConfig();
        }

        var config = LoadJson<PhysicsConfig>(path, "config");
        if (!config.Validate(out string reason))
        {
            throw new RefusedInputException("config: " + reason);
        }

        return config;
    }

    /// <summary>
    /// Loads a plugin DLL by path into the default context (the plugin binds to the harness's SDK copy) and returns a factory for fresh instances.
    /// Trusted first-party DLLs only: loading runs the plugin's code in this process; there is no sandbox.
    /// </summary>
    public static Func<IPhysicsPlugin> LoadPlugin(string dllPath)
    {
        if (!File.Exists(dllPath))
        {
            throw new RefusedInputException($"plugin: file not found: {dllPath}");
        }

        Type type;
        try
        {
            Assembly asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(dllPath));
            Type[] candidates = Array.FindAll(asm.GetTypes(), t => typeof(IPhysicsPlugin).IsAssignableFrom(t) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null);
            if (candidates.Length != 1)
            {
                throw new RefusedInputException($"plugin: expected exactly one public IPhysicsPlugin with a parameterless constructor in {Path.GetFileName(dllPath)}, found {candidates.Length}");
            }

            type = candidates[0];
        }
        catch (Exception ex) when (ex is BadImageFormatException || ex is FileLoadException || ex is ReflectionTypeLoadException || ex is FileNotFoundException)
        {
            throw new RefusedInputException($"plugin: cannot load {Path.GetFileName(dllPath)}: {ex.Message}");
        }

        return () => (IPhysicsPlugin)Activator.CreateInstance(type)!;
    }
}
