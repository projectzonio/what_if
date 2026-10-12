using System.Reflection;
using System.Text;
using NightRacer.Physics;
using NightRacer.Physics.PluginHost;
using NightRacer.Physics.PluginManifest;
using NightRacer.Physics.PluginTool;

// Plugin packaging / validation CLI (RG-022). Exit codes: 0 ok, 1 rejected / failed, 2 usage error.
//   validate <folder|root>      full loader check on CoreCLR (manifest + load + SDK identity + Info); a folder with plugin.json is one plugin, otherwise a root
//   hash <file>                 lower-case SHA-256 for the manifest "sha256"
//   pack --dll <file> --id <id> --name <name> --out <root> [--config <file>]
//                               copies the DLL (+ config) to <root>/<id>/ and writes plugin.json from the plugin's own Info (version, apiVersion, capabilities)
//   make-broken <root> --fixtures-dll <file> --sdk-dll <file> [--table <out.tsv>]
//                               writes the RG-022 table of broken folders
if (args.Length == 0)
{
    return Usage();
}

try
{
    return args[0] switch
    {
        "validate" when args.Length == 2 => Validate(args[1]),
        "hash" when args.Length == 2 => Hash(args[1]),
        "pack" => Pack(Options(args, 1)),
        "make-broken" when args.Length >= 2 => MakeBroken(args[1], Options(args, 2)),
        _ => Usage(),
    };
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine("usage error: " + ex.Message);
    return 2;
}

static int Usage()
{
    Console.Error.WriteLine("usage: validate <folder|root> | hash <file> | pack --dll <file> --id <id> --name <name> --out <root> [--config <file>] | make-broken <root> --fixtures-dll <file> --sdk-dll <file> [--table <file>]");
    return 2;
}

static Dictionary<string, string> Options(string[] a, int start)
{
    var o = new Dictionary<string, string>(StringComparer.Ordinal);
    for (int i = start; i < a.Length; i += 2)
    {
        if (!a[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= a.Length)
        {
            throw new ArgumentException("expected --name value pairs, got '" + a[i] + "'");
        }

        o[a[i]] = a[i + 1];
    }

    return o;
}

static string Need(Dictionary<string, string> o, string key)
    => o.TryGetValue(key, out string? v) && v.Length > 0 ? v : throw new ArgumentException("missing " + key);

static int Validate(string path)
{
    bool single = File.Exists(Path.Combine(path, PluginManifestData.FileName));
    PluginCatalog c = single
        ? PluginCatalog.Inspect(path, PhysicsSdk.CurrentApi, PhysicsCapabilities.None)
        : PluginCatalog.Discover(path);
    foreach (string line in c.DescribeLines())
    {
        Console.WriteLine(line);
    }

    bool ok = c.Failures.Count == 0 && c.RootIssues.Count == 0 && c.Offered.Count > 0;
    Console.WriteLine(ok ? "VALID" : "REJECTED");
    return ok ? 0 : 1;
}

static int Hash(string file)
{
    Console.WriteLine(PluginFolderValidator.Sha256Hex(file));
    return 0;
}

static int Pack(Dictionary<string, string> o)
{
    string dll = Path.GetFullPath(Need(o, "--dll"));
    string id = Need(o, "--id");
    string name = Need(o, "--name");
    string root = Path.GetFullPath(Need(o, "--out"));
    o.TryGetValue("--config", out string? config);

    string dir = Path.Combine(root, id);
    if (Directory.Exists(dir))
    {
        Directory.Delete(dir, true);
    }

    Directory.CreateDirectory(dir);
    string dllName = Path.GetFileName(dll);
    string target = Path.Combine(dir, dllName);
    File.Copy(dll, target);
    string? configName = null;
    if (!string.IsNullOrEmpty(config))
    {
        configName = Path.GetFileName(config);
        File.Copy(config, Path.Combine(dir, configName));
    }

    // Read the declaration from the plugin itself, so the manifest and Info cannot drift apart. Loaded from the packaged copy.
    Assembly asm = Assembly.LoadFrom(target);
    var found = new List<(Type Type, PhysicsPluginInfo Info)>();
    foreach (Type t in asm.GetExportedTypes())
    {
        if (!t.IsClass || t.IsAbstract || !typeof(IPhysicsPlugin).IsAssignableFrom(t) || t.GetConstructor(Type.EmptyTypes) == null)
        {
            continue;
        }

        try
        {
            var p = (IPhysicsPlugin)Activator.CreateInstance(t)!;
            if (p.Info.Name == id)
            {
                found.Add((t, p.Info));
            }
        }
        catch (Exception ex) when (ex is TargetInvocationException || ex is InvalidOperationException)
        {
            // a fixture that throws on purpose is never the one being packaged
        }
    }

    if (found.Count != 1)
    {
        Console.Error.WriteLine("pack: expected exactly one IPhysicsPlugin type with Info.Name == '" + id + "' in " + dllName + ", found " + found.Count);
        return 1;
    }

    (Type type, PhysicsPluginInfo info) = found[0];
    string sha = PluginFolderValidator.Sha256Hex(target);
    string text = ManifestWriter.Write(id, name, info.Version, info.RequiredApi, dllName, type.FullName!, sha, info.Provides, configName);
    File.WriteAllText(Path.Combine(dir, PluginManifestData.FileName), text, new UTF8Encoding(false));

    // The assembly is loaded in this process already, so only the manifest stage is re-checked here; `validate` (a new process) runs the loader.
    PluginValidationResult v = PluginFolderValidator.Validate(dir, PhysicsSdk.CurrentApi);
    Console.WriteLine("packed " + id + " " + info.Version + " -> " + dir + " sha256=" + sha + (configName != null ? " config=" + configName : "") + ": " + (v.Ok ? "manifest OK" : v.Describe()));
    return v.Ok ? 0 : 1;
}

static int MakeBroken(string root, Dictionary<string, string> o)
{
    List<BrokenCase> cases = BrokenFolderTable.Generate(Path.GetFullPath(root), Path.GetFullPath(Need(o, "--fixtures-dll")), Path.GetFullPath(Need(o, "--sdk-dll")));
    var sb = new StringBuilder("folder\tcase\texpected_stage\texpected_code\texpectation\n");
    foreach (BrokenCase c in cases)
    {
        sb.Append(Path.GetFileName(c.Folder)).Append('\t').Append(c.Case).Append('\t').Append(c.ExpectedStage).Append('\t').Append(c.ExpectedCode).Append('\t').Append(c.Expectation).Append('\n');
    }

    Console.Write(sb.ToString());
    if (o.TryGetValue("--table", out string? table))
    {
        File.WriteAllText(table, sb.ToString(), new UTF8Encoding(false));
    }

    return 0;
}
