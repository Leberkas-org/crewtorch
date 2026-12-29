// Collects the licences of every package that is shipped. Fails when one is not in the allowed list.
// Usage: dotnet run build/licences.cs -- <output file>   (after dotnet restore)
using System.Text.Json;
using System.Xml.Linq;

string[] allowed = ["MIT", "MIT-0", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "ISC", "Zlib", "0BSD"];
// Packages without a licence expression. Each was read by a person.
var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    ["Avalonia.Angle.Windows.Natives"] = "BSD-3-Clause",
};

var root = Directory.GetCurrentDirectory();
var packages = new SortedDictionary<string, (string Folder, string Name)>(StringComparer.OrdinalIgnoreCase);
foreach (var project in Directory.GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories))
{
    var assets = Path.Combine(Path.GetDirectoryName(project)!, "obj", "project.assets.json");
    if (!File.Exists(assets)) return Fail($"{Path.GetFileName(project)} is not restored. Run dotnet restore first.");
    using var json = JsonDocument.Parse(File.ReadAllText(assets));
    var folders = json.RootElement.GetProperty("packageFolders").EnumerateObject().Select(f => f.Name).ToList();
    foreach (var library in json.RootElement.GetProperty("libraries").EnumerateObject())
    {
        if (library.Value.GetProperty("type").GetString() != "package") continue;
        var folder = folders.Select(f => Path.Combine(f, library.Value.GetProperty("path").GetString()!)).First(Directory.Exists);
        packages[library.Name] = (folder, library.Name.Split('/')[0]);
    }
}

var bad = new List<string>();
using var output = new StringWriter { NewLine = "\n" };
output.WriteLine("Crewtorch uses these components.");
foreach (var (id, (folder, name)) in packages)
{
    var data = XDocument.Load(Directory.GetFiles(folder, "*.nuspec").Single()).Root!.Elements().Single(e => e.Name.LocalName == "metadata");
    string? Text(string element) => data.Elements().FirstOrDefault(e => e.Name.LocalName == element)?.Value.Trim();
    var licence = data.Elements().FirstOrDefault(e => e.Name.LocalName == "license");
    var expression = licence?.Attribute("type")?.Value == "expression" ? licence.Value.Trim() : known.GetValueOrDefault(name);
    if (expression is null || !allowed.Contains(expression))
        bad.Add($"{id}: {expression ?? licence?.Value ?? Text("licenseUrl") ?? "no licence given"}");
    output.WriteLine($"\n{new string('-', 80)}\n{id}\nLicence: {expression}\n{Text("copyright") ?? "Copyright " + Text("authors")}\n{Text("projectUrl")}");
    // The full text where the package brings it, and the notices of what is inside the package.
    foreach (var file in Directory.GetFiles(folder).Where(f => Path.GetFileName(f) is var n
        && (n.StartsWith("licen", StringComparison.OrdinalIgnoreCase) || n.Contains("notice", StringComparison.OrdinalIgnoreCase))).Order())
        output.WriteLine($"\n{File.ReadAllText(file).ReplaceLineEndings("\n").Trim()}");
}
if (bad.Count > 0) return Fail("Not in the allowed list:\n" + string.Join("\n", bad));
if (args is [var target]) File.WriteAllText(target, output.ToString());
Console.WriteLine($"{packages.Count} packages, all with an allowed licence.");
return 0;

static int Fail(string why)
{
    Console.Error.WriteLine(why);
    return 1;
}
