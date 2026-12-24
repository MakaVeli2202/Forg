using Forge.Models;
using Forge.Services;
using Forge.Services.PackageManager;
using Forge.Views;
using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using System.Text.RegularExpressions;

// A real child process exercises both redirected pipes without touching Windows services.
if (args is ["fixture", var result])
{
    Console.Error.Write(new string('e', 200000));
    Console.Write("fixture");
    return int.Parse(result);
}

int passed = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine($"PASS {++passed} {description}");
}

async Task Throws<T>(Func<Task> action, string description) where T : Exception
{
    try { await action(); }
    catch (T) { Check(true, description); return; }
    throw new Exception(description);
}

var apps = AppService.LoadApps();
Check(apps.Count > 0 && apps.All(a => File.Exists("Forge" + a.Icon)), $"{apps.Count} catalog icons");
var directory = Directory.CreateTempSubdirectory("forge-selection-");
try
{
    string path = Path.Combine(directory.FullName, "selection.json");
    var chosen = apps.Take(2).ToArray();
    foreach (var app in chosen) app.IsSelected = true;
    AppSelectionFile.Save(path, apps);
    Check(AppSelectionFile.Read(path).SetEquals(chosen.Select(AppSelectionFile.Key)), "selection file round-trip");
    AppSelectionFile.Save(path, []);
    Check(AppSelectionFile.Read(path).Count == 0, "replace selection file atomically");
    File.WriteAllText(path, """{"Version":1,"Apps":["winget:Example.App","WINGET:example.app"]}""");
    Check(AppSelectionFile.Read(path).Count == 1, "selection IDs are case-insensitive");
    File.WriteAllText(path, """{"Version":1,"Apps":[],"command":"unsafe"}""");
    await Throws<JsonException>(() => Task.FromResult(AppSelectionFile.Read(path)), "selection rejects command fields");
    File.WriteAllText(path, """{"Version":2,"Apps":[]}""");
    await Throws<InvalidDataException>(() => Task.FromResult(AppSelectionFile.Read(path)), "selection rejects unknown versions");
    File.WriteAllText(path, new string(' ', 70000));
    await Throws<InvalidDataException>(() => Task.FromResult(AppSelectionFile.Read(path)), "selection rejects large files");
}
finally
{
    directory.Delete(recursive: true);
}
Check(apps.DistinctBy(AppSelectionFile.Key, StringComparer.OrdinalIgnoreCase).Count() == apps.Count,
    "catalog selection identifiers are unique");
var tweaks = JsonSerializer.Deserialize<List<TweakItem>>(File.ReadAllText("Forge/Config/tweaks.json"))!;
Check(tweaks.Count > 0 && tweaks.DistinctBy(t => t.Id).Count() == tweaks.Count, $"{tweaks.Count} unique tweak IDs");
var dns = JsonDocument.Parse(File.ReadAllText("Forge/Config/dns.json")).RootElement;
Check(tweaks.Single(t => t.Id == "changedns").ComboItems!.All(x =>
    x is "Default" or "DHCP" || dns.TryGetProperty(x, out _)), "DNS provider references");

Check(tweaks.All(t => t.IsButton || t.IsCheckbox || t.IsCombobox), "tweak control coverage");
var catalogItem = new AppItem { Name = "Example", WingetId = "Vendor.App" };
Check(DetectionService.LineMatchesApp("Localized name   Vendor.App   1.0", catalogItem), "exact installed ID");
Check(!DetectionService.LineMatchesApp("Example  Vendor.AppPro  1.0", catalogItem), "similar product excluded");
Check(!DetectionService.LineMatchesApp("Example  Unrelated  Vendor.App", catalogItem), "wrong column excluded");
var xaml = string.Join("\n", Directory.EnumerateFiles("Forge", "*.xaml", SearchOption.AllDirectories)
    .Select(File.ReadAllText));
var keys = Regex.Matches(xaml, "x:Key=\\\"([^\\\"]+)\\\"").Select(m => m.Groups[1].Value).ToHashSet();
Check(Regex.Matches(xaml, @"\{StaticResource ([\w.]+)\}").All(m => keys.Contains(m.Groups[1].Value)), "static resource names");
foreach (var file in Directory.GetFiles("Forge/Views", "*.xaml").Append("Forge/MainWindow.xaml"))
{
    var attributes = XDocument.Load(file).Descendants().Attributes();
    var handlers = attributes.Where(a => a.Name.LocalName is "Click" or "Loaded" or "Checked" or "Unchecked"
        or "SelectionChanged" or "KeyDown" or "TextChanged" or "MouseLeftButtonUp" or "MouseLeftButtonDown");
    string code = File.ReadAllText(file + ".cs");
    Check(handlers.All(h => Regex.IsMatch(code, @"\b" + Regex.Escape(h.Value) + @"\s*\(")), file + " event targets");
}

var shell = File.ReadAllText("Forge/MainWindow.xaml.cs");
foreach (string page in new[] { "Home", "Apps", "Tweaks", "System", "Updates", "Drivers", "Iso", "Settings" })
    Check(shell.Contains($"case \"{page.ToLowerInvariant()}\":") && shell.Contains($"new {page}View()"), page + " route");

Check(DriverFilter.Matches("Needs attention only", "Audio", 28), "missing driver visible");
Check(!DriverFilter.Matches("Needs attention only", "Audio", 0), "healthy device excluded");
Check(DriverFilter.Matches("Audio", "Audio", 28), "problem visible in class");
Check(!DriverFilter.Matches("Display", "Audio", 28), "different class excluded");

foreach (var app in apps.Where(a => !a.IsGitHubSource && string.IsNullOrEmpty(a.InstallUrl)))
    _ = WingetPackageManager.Plan("install", app.WingetId, app.Source);
var plan = WingetPackageManager.Plan("install", "Vendor.App", null);
Check(!plan.UseShellExecute && plan.ArgumentList.Contains("--exact") && plan.ArgumentList.Contains("winget"), "exact package dry run");
foreach (var id in new[] { "", "--force", "Vendor.App --force", "bad\n", "a\"b" })
    await Throws<ArgumentException>(() => Task.FromResult(WingetPackageManager.Plan("install", id, null)), "invalid package rejected");
await Throws<ArgumentException>(() => Task.FromResult(WingetPackageManager.Plan("install", "X", "github")), "unknown source rejected");

Task<string> Child(int exit) => ProcessRunner.ExecuteAsync(new ProcessStartInfo(Environment.ProcessPath!)
{
    ArgumentList = { "fixture", exit.ToString() }, RedirectStandardOutput = true, RedirectStandardError = true,
    UseShellExecute = false
}).WaitAsync(TimeSpan.FromSeconds(15));
Check(await Child(0) == "fixture", "concurrent stdout and stderr drain");
await Throws<InvalidOperationException>(() => Child(7), "nonzero exit fails");

var fake = new FakeManager();
var service = new InstallService(fake);
var first = new AppItem { WingetId = "Vendor.One" };
var second = new AppItem { WingetId = "Vendor.Two" };
fake.AfterCall = service.Cancel;
await service.InstallAppsAsync([first, second]);
Check(fake.Calls == 1 && first.IsInstalled && !second.IsInstalled, "stop at package boundary");
fake.AfterCall = () => throw new IOException("private fixture text");
string log = "";
service.OutputLine += (_, line) => log += line;
await service.UninstallAppsAsync([first]);
Check(first.Status == AppStatus.Failed && first.IsInstalled, "failed uninstall retains installed state");
await service.UpgradeAppsAsync([first]);
Check(first.Status == AppStatus.Failed && !log.Contains("private"), "failure redaction");
await service.InstallAppsAsync([second]);
Check(!second.IsInstalled && second.Status == AppStatus.Failed, "failed install");
var manual = apps.Where(a => a.IsGitHubSource || !string.IsNullOrEmpty(a.InstallUrl)).ToList();
await service.InstallAppsAsync(manual);
Check(fake.Calls == 4 && manual.All(a => !a.IsInstalled), "no unchecked external installs");

var progress = new ProgressRecorder();
using var sample = new MemoryStream("abc"u8.ToArray());
Check(await IsoVerifier.HashAsync(sample, progress, default) ==
    "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD" && progress.Last == 100, "SHA-256 known answer and progress");
await Throws<InvalidDataException>(() => IsoVerifier.HashAsync(new MemoryStream(), progress, default), "empty input");
sample.Position = 0;
await Throws<OperationCanceledException>(() => IsoVerifier.HashAsync(sample, progress, new CancellationToken(true)), "cancel verification");
Console.WriteLine($"{passed} checks passed");
return 0;

sealed class ProgressRecorder : IProgress<int>
{
    public int Last;
    public void Report(int value) => Last = value;
}

sealed class FakeManager : IPackageManager
{
    public int Calls;
    public Action? AfterCall;
    private Task Record() { Calls++; AfterCall?.Invoke(); return Task.CompletedTask; }
    public Task InstallAsync(string id, string? source) => Record();
    public Task UpgradeAsync(string id, string? source) => Record();
    public Task UninstallAsync(string id, string? source) => Record();
}
