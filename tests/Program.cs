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
var official = apps.Select(OfficialInstaller.For).OfType<OfficialInstaller>().ToList();
Check(official.Count == 2, "both official installers");
if (args is ["check-releases"])
{
    foreach (var item in official.Append(OfficialInstaller.ForgeSetup))
        await item.RunAsync(Console.WriteLine, default, proceed: _ => false);
    return 0;
}
Check(!OfficialInstaller.Matches("1.1.1", new Version(1,1,2)), "zero exit with stale registration rejected");
Check(OfficialInstaller.Matches("1.1.2.0", new Version(1,1,2)), "target registered");
foreach (var installer in args is ["official-smoke"] ? official.AsEnumerable() : official.Append(OfficialInstaller.ForgeSetup))
{
    if (args is ["official-smoke"])
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" ||
            Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted" ||
            !OperatingSystem.IsWindows()) throw new InvalidOperationException("Requires a disposable Windows runner.");
        Check(!installer.Installed(), "clean runner");
        Version? target = null;
        await installer.RunAsync(Console.WriteLine, default, proceed: v => { target = v; return true; }, launch: async path =>
        {
            using var setup = Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = false,
                Arguments = "/VERYSILENT /NORESTART /TASKS=\"\""
            })!;
            await setup.WaitForExitAsync();
            Check(setup.ExitCode == 0 && target != null && installer.Installed(target), $"confirmed {installer.Repo}");
        });
        continue;
    }
    foreach (var scenario in new[] { "ok", "missing", "prerelease", "digest", "manifest", "draft", "badtag", "size", "redirect", "cancel" })
    {
        using var http = new HttpClient(new ReleaseFixture(installer, scenario));
        using var stop = new CancellationTokenSource();
        bool launched = false;
        async Task Run() => await installer.RunAsync(message =>
        {
            if (scenario == "cancel" && message.Contains("downloaded")) stop.Cancel();
        }, stop.Token, http, path =>
        {
            launched = File.ReadAllText(path) == "fixture" && Path.GetFileName(path) == installer.FileName;
            return Task.CompletedTask;
        });
        if (scenario == "ok") await Run();
        else if (scenario == "cancel") await Throws<OperationCanceledException>(Run, scenario);
        else if (scenario == "missing") await Throws<InvalidOperationException>(Run, scenario);
        else await Throws<InvalidDataException>(Run, scenario);
        Check(launched == (scenario == "ok"), $"{installer.FileName} {scenario} launch guard");
    }
}
if (args is ["official-smoke"]) return 0;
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
foreach (string page in new[] { "Home", "Apps", "Tweaks", "System", "Gaming", "Updates", "Drivers", "Iso", "Settings" })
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
var manual = apps.Where(a => (a.IsGitHubSource && OfficialInstaller.For(a) == null) || !string.IsNullOrEmpty(a.InstallUrl)).ToList();
await service.InstallAppsAsync(manual);
Check(fake.Calls == 4 && manual.All(a => !a.IsInstalled), "no unchecked external installs");

var progress = new ProgressRecorder();
using var sample = new MemoryStream("abc"u8.ToArray());
Check(await IsoVerifier.HashAsync(sample, progress, default) ==
    "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD" && progress.Last == 100, "SHA-256 known answer and progress");
await Throws<InvalidDataException>(() => IsoVerifier.HashAsync(new MemoryStream(), progress, default), "empty input");
sample.Position = 0;
await Throws<OperationCanceledException>(() => IsoVerifier.HashAsync(sample, progress, new CancellationToken(true)), "cancel verification");
Check(!TweakRecovery.CanRestoreCatalogDefaults(new TweakItem { InvokeScript = "fixture" }),
    "no pretend rollback for a script without an undo recipe");
Check(TweakRecovery.CanRestoreCatalogDefaults(new TweakItem
    { Registry = [new TweakRegistryEntry { OriginalValue = "<RemoveEntry>" }] }),
    "default restoration recognizes declared registry deletion");
Check(!TweakRecovery.CanRestoreCatalogDefaults(new TweakItem
    { Services = [new TweakServiceEntry { StartupType = "Manual" }] }),
    "default restoration requires every service default");
Check(!TweakRecovery.CanRestoreCatalogDefaults(new TweakItem
    { Registry = [new TweakRegistryEntry { Value = "1" }] }),
    "missing prior catalog value blocks default restoration");

var isoRoot = Directory.CreateTempSubdirectory("forge-iso-test-");
try
{
    string media = Directory.CreateDirectory(Path.Combine(isoRoot.FullName, "Setup media #1")).FullName;
    string output = Path.Combine(isoRoot.FullName, "created.iso");
    await Throws<InvalidDataException>(() => Task.FromResult(IsoBuilder.Plan(media, output)), "incomplete setup media rejected");
    foreach (var (file, size) in new (string, int)[]
    {
        ("setup.exe", 20), ("sources/boot.wim", 8), ("sources/install.wim", 12),
        ("boot/etfsboot.com", 2048), ("efi/microsoft/boot/efisys.bin", 1474560)
    })
    {
        string target = Path.Combine(media, file);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, new byte[size]);
    }
    await Throws<InvalidDataException>(() => Task.FromResult(IsoBuilder.Plan(media, Path.Combine(media, "nested.iso"))),
        "ISO destination cannot be inside the source");
    await Throws<InvalidDataException>(() => Task.FromResult(IsoBuilder.Plan(media, output + ".tmp")),
        "ISO destination extension validated");
    var isoPlan = IsoBuilder.Plan(media, output);
    Check(isoPlan.Files.Count == 5 && isoPlan.Bytes > 0, "authoring preview lists and sizes setup files");
    var stages = new IsoProgressRecorder();
    string fakeTool = Path.Combine(isoRoot.FullName, "oscdimg fixture.exe");
    async Task FakeIso(ProcessStartInfo start, IProgress<IsoBuildProgress> _, CancellationToken token)
    {
        Check(!start.UseShellExecute && start.FileName == fakeTool &&
            start.ArgumentList.Count(argument => argument.StartsWith("-bootdata:", StringComparison.Ordinal)) == 1 &&
            start.ArgumentList.Contains("media") && start.ArgumentList.Contains("image.iso"),
            "authoring sends one dual-boot argument with no shell");
        Check(File.Exists(Path.Combine(start.WorkingDirectory, "media", "sources", "install.wim")),
            "authoring tool sees the staged snapshot");
        byte[] image = new byte[32 * 2048];
        int offset = 17 * 2048;
        "CD001"u8.CopyTo(image.AsSpan(offset + 1));
        "EL TORITO SPECIFICATION"u8.CopyTo(image.AsSpan(offset + 7));
        image[offset + 71] = 22;
        int bootCatalog = 22 * 2048;
        image[bootCatalog] = 1;
        image[bootCatalog + 30] = 0x55;
        image[bootCatalog + 31] = 0xaa;
        image[bootCatalog + 32] = 0x88;
        image[bootCatalog + 64] = 0x91;
        image[bootCatalog + 65] = 0xef;
        image[bootCatalog + 66] = 1;
        image[bootCatalog + 96] = 0x88;
        await File.WriteAllBytesAsync(Path.Combine(start.WorkingDirectory, "image.iso"), image, token);
    }
    string digest = await IsoBuilder.BuildAsync(isoPlan, fakeTool, stages, default, FakeIso);
    using (var created = File.OpenRead(output))
        Check(digest == await IsoVerifier.HashAsync(created, progress, default), "published image hash matches output");
    Check(stages.Last?.Percent == 100, "authoring reports final hash progress");
    await Throws<IOException>(() => Task.FromResult(IsoBuilder.Plan(media, output)), "ISO never overwrites an existing file");
    Check(!Directory.EnumerateDirectories(isoRoot.FullName, ".forge-iso-*").Any(), "successful build removes staging");
    string failed = Path.Combine(isoRoot.FullName, "failed.iso");
    var failingPlan = IsoBuilder.Plan(media, failed);
    await Throws<InvalidDataException>(() => IsoBuilder.BuildAsync(failingPlan, fakeTool, stages, default,
        (start, _, token) => File.WriteAllTextAsync(Path.Combine(start.WorkingDirectory, "image.iso"), "not an ISO", token)),
        "invalid authoring output is rejected");
    Check(!File.Exists(failed) && !Directory.EnumerateDirectories(isoRoot.FullName, ".forge-iso-*").Any(),
        "failed build publishes nothing and removes staging");
    using var cancelIso = new CancellationTokenSource();
    await Throws<OperationCanceledException>(() => IsoBuilder.BuildAsync(failingPlan, fakeTool, stages, cancelIso.Token,
        (_, _, token) =>
        {
            cancelIso.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }), "cancelled authoring publishes nothing");
    Check(!File.Exists(failed) && !Directory.EnumerateDirectories(isoRoot.FullName, ".forge-iso-*").Any(),
        "cancelled build removes temporary files");
    var racePlan = IsoBuilder.Plan(media, failed);
    await Throws<IOException>(() => IsoBuilder.BuildAsync(racePlan, fakeTool, stages, default,
        async (start, indicator, token) =>
        {
            await FakeIso(start, indicator, token);
            await File.WriteAllTextAsync(failed, "existing result", token);
        }), "destination creation race does not overwrite another file");
    Check(File.ReadAllText(failed) == "existing result", "newly occupied destination stays intact");
    var changedPlan = IsoBuilder.Plan(media, Path.Combine(isoRoot.FullName, "changed.iso"));
    File.AppendAllText(Path.Combine(media, "setup.exe"), "changed");
    await Throws<IOException>(() => IsoBuilder.BuildAsync(changedPlan, fakeTool, stages, default, FakeIso),
        "source mutation after review is detected");

    if (OperatingSystem.IsWindows() && WindowsAdk.FindOscdimg() != null)
    {
        string oscdimg = await WindowsAdk.RequireSignedOscdimgAsync();
        string actualOutput = Path.Combine(isoRoot.FullName, "adk-synthetic.iso");
        await IsoBuilder.BuildAsync(IsoBuilder.Plan(media, actualOutput), oscdimg, stages, default);
        Check(new FileInfo(actualOutput).Length > 32768, "signed Microsoft Oscdimg authors a synthetic image");
    }
    else
    {
        if (Environment.GetEnvironmentVariable("FORGE_REQUIRE_ADK") == "1")
            throw new InvalidOperationException("The signed Oscdimg integration is required for this run.");
        Console.WriteLine("SKIP Oscdimg integration: Windows ADK Deployment Tools were not found.");
    }
}
finally
{
    isoRoot.Delete(recursive: true);
}
var powerRoot = Directory.CreateTempSubdirectory("forge-power-test-");
try
{
    var original = Guid.Parse("deaf0000-0000-4000-8000-000000000009");
    var active = original;
    var target = GamingPower.Profiles.Single(profile => profile.Id == "performance");
    string history = Path.Combine(powerRoot.FullName, "recovery.json");
    int changes = 0;
    bool failNext = false;
    var power = new GamingPower(history, arguments =>
    {
        switch (arguments)
        {
            case ["/getactivescheme"]:
                return Task.FromResult($"Power plan ({active:D})");
            case ["/list"]:
                return Task.FromResult($"{original:D} Custom\n{target.Scheme:D} High performance");
            case ["/setactive", var id]:
                if (!File.Exists(history)) throw new Exception("The plan changed without a recovery record.");
                changes++;
                if (failNext) throw new IOException("simulated Windows failure");
                active = Guid.Parse(id);
                return Task.FromResult("");
            default: throw new Exception("Unexpected argument in PowerCfg fixture.");
        }
    });
    var preview = await power.PreviewAsync(target);
    Check(changes == 0 && preview.Original == original && !File.Exists(history), "gaming preview is read-only");
    await Throws<InvalidOperationException>(() => power.PreviewAsync(GamingPower.Profiles[0]), "unavailable power plan rejected");
    await power.ApplyAsync(preview);
    Check(active == target.Scheme && power.Pending() == preview, "gaming apply preserves original plan");
    active = Guid.NewGuid();
    await Throws<InvalidOperationException>(() => power.RestoreAsync(preview), "rollback respects changes made by other software");
    active = target.Scheme;
    await power.RestoreAsync(preview);
    Check(active == original && !File.Exists(history), "rollback restores exact custom plan and clears record");
    failNext = true;
    await Throws<IOException>(() => power.ApplyAsync(preview), "power failure is surfaced");
    Check(File.Exists(history) && active == original, "power failure retains recovery record");
    await power.RestoreAsync(preview);
    Check(!File.Exists(history) && active == original, "reviewed recovery clears a failed operation already at original");
    active = Guid.NewGuid();
    int before = changes;
    await Throws<InvalidOperationException>(() => power.ApplyAsync(preview), "power preview invalidated by external change");
    Check(changes == before && !File.Exists(history), "stale power preview performs no write");
    string profilePath = Path.Combine(powerRoot.FullName, "profile.json");
    GamingPower.Export(profilePath, target);
    Check(GamingPower.Import(profilePath) == target, "allowlisted gaming profile round-trip");
    File.WriteAllText(profilePath, """{"Version":1,"Profile":"performance","Script":"ignored"}""");
    await Throws<JsonException>(() => Task.FromResult(GamingPower.Import(profilePath)), "gaming import rejects script fields");
    File.WriteAllText(profilePath, """{"Version":1,"Profile":"arbitrary-guid"}""");
    await Throws<InvalidDataException>(() => Task.FromResult(GamingPower.Import(profilePath)), "gaming import rejects unknown profile");
}
finally
{
    powerRoot.Delete(recursive: true);
}
Console.WriteLine($"{passed} checks passed");
return 0;

sealed class IsoProgressRecorder : IProgress<IsoBuildProgress>
{
    public IsoBuildProgress? Last;
    public void Report(IsoBuildProgress value) => Last = value;
}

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

sealed class ReleaseFixture(OfficialInstaller installer, string scenario) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        string Hash(string value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
        string name = installer.FileName;
        string sums = Hash(scenario == "manifest" ? "other" : "fixture") + "  " + name;
        object Asset(string file, string data) => new
        {
            name = file, size = data.Length + (scenario == "size" ? 1 : 0), digest = "sha256:" + Hash(data),
            browser_download_url = $"https://github.com/{installer.Repo}/releases/download/v1.2.3/{file}"
        };
        var release = new
        {
            tag_name = scenario == "badtag" ? "v01.2.3" : "v1.2.3", draft = scenario == "draft", prerelease = scenario == "prerelease",
            assets = new[] { Asset(scenario == "missing" ? "other.exe" : name, "fixture"), Asset("SHA256SUMS.txt", sums) }
        };
        var url = request.RequestUri!;
        if (scenario == "redirect" && url.AbsolutePath.EndsWith(name))
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Found)
                { Headers = { Location = new Uri("https://example.org/untrusted") } });
        string body = url.Host == "api.github.com" ? JsonSerializer.Serialize(release) :
            url.AbsolutePath.EndsWith(".txt") ? sums : scenario == "digest" ? "tamper!" : "fixture";
        return Task.FromResult(new HttpResponseMessage { Content = new StringContent(body) });
    }
}
