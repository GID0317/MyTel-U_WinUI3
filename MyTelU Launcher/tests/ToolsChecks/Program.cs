using System.Xml.Linq;
using MyTelU_Launcher.Contracts.Services;
using MyTelU_Launcher.Models;
using MyTelU_Launcher.ViewModels;

int checks = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checks++;
    Console.WriteLine("PASS " + message);
}

static string[] Entries(IEnumerable<ToolItem> tools) => tools.Select(t => $"{t.Name}|{t.Icon}|{t.Url}|{t.Category}").ToArray();
var settings = new SettingsFake();
var vm = new OpenCommunityToolsViewModel(settings);
var originalTools = Entries(vm.Tools);
var originalCommunity = Entries(vm.CommunityTools);
Check(vm.Tools.Count == 6 && vm.CommunityTools.Count == 2, "Fresh settings retain the existing defaults");
var tool = vm.Tools[2];
vm.MoveToolToGroup(tool, true, 1);
Check(vm.Tools.Count == 5 && vm.CommunityTools.Count == 3, "Moving across groups removes one item and inserts exactly one");
Check(vm.CommunityTools[1].Url == tool.Url && vm.CommunityTools[1].Category == "Community", "Drop position and destination category are preserved");
Check(tool.Category == "Tools", "Moving a default does not mutate shared default templates");
Check(!settings.HasDeletedDefaults, "Moving a default is not recorded as deleting it");
var movedTools = Entries(vm.Tools);
var movedCommunity = Entries(vm.CommunityTools);
var reloaded = new OpenCommunityToolsViewModel(settings);
Check(Entries(reloaded.Tools).SequenceEqual(movedTools) && Entries(reloaded.CommunityTools).SequenceEqual(movedCommunity),
    "Restart preserves both groups and their exact order without restoring a moved default");
vm.MoveToolToGroup(tool, true);
Check(Entries(vm.CommunityTools).SequenceEqual(movedCommunity), "A stale drag item cannot be moved a second time");
vm.MoveToolToGroup(vm.CommunityTools[1], false, 2);
Check(Entries(vm.Tools).SequenceEqual(originalTools) && Entries(vm.CommunityTools).SequenceEqual(originalCommunity),
    "Moving back restores all names, icons, URLs, categories and ordering");

var first = vm.Tools[0];
vm.MoveToolDown(first, vm.Tools);
Check(ReferenceEquals(vm.Tools[1], first), "Existing move-down behavior is unchanged");
vm.MoveToolUp(first, vm.Tools);
Check(Entries(vm.Tools).SequenceEqual(originalTools), "Existing move-up behavior is unchanged");

while (vm.Tools.Count > 0) vm.MoveToolToGroup(vm.Tools[0], true);
var allCommunity = Entries(vm.CommunityTools);
var emptyToolsReload = new OpenCommunityToolsViewModel(settings);
Check(emptyToolsReload.Tools.Count == 0 && Entries(emptyToolsReload.CommunityTools).SequenceEqual(allCommunity),
    "An empty Tools group remains empty after restart when all defaults were moved");
while (vm.CommunityTools.Count > 0) vm.MoveToolToGroup(vm.CommunityTools[0], false);
var allTools = Entries(vm.Tools);
var emptyCommunityReload = new OpenCommunityToolsViewModel(settings);
Check(emptyCommunityReload.CommunityTools.Count == 0 && Entries(emptyCommunityReload.Tools).SequenceEqual(allTools),
    "An empty Community Tools group remains empty after restart");

var boundarySettings = new SettingsFake();
var boundaries = new OpenCommunityToolsViewModel(boundarySettings);
string lastUrl = boundaries.Tools[^1].Url;
boundaries.MoveToolToGroup(boundaries.Tools[^1], true, -1);
Check(boundaries.CommunityTools[0].Url == lastUrl, "Drops before the first item insert at the beginning");
boundaries.MoveToolToGroup(boundaries.CommunityTools[0], false, int.MaxValue);
Check(boundaries.Tools[^1].Url == lastUrl, "Drops after the last item insert at the end");

boundaries.DuplicateTool(boundaries.Tools[0], boundaries.Tools);
var duplicate = boundaries.Tools[1];
boundaries.MoveToolToGroup(duplicate, true);
var duplicatesReloaded = new OpenCommunityToolsViewModel(boundarySettings);
Check(duplicatesReloaded.Tools.Any(t => t.Url == duplicate.Url) && duplicatesReloaded.CommunityTools.Any(t => t.Url == duplicate.Url)
    && duplicatesReloaded.Tools.Count + duplicatesReloaded.CommunityTools.Count == 9,
    "Intentional duplicate tools in different groups are retained on restart");

var defaults = new OpenCommunityToolsViewModel(new SettingsFake());
Check(Entries(defaults.Tools).SequenceEqual(originalTools) && Entries(defaults.CommunityTools).SequenceEqual(originalCommunity),
    "Fresh or reset defaults remain in their original categories after earlier moves");
var migrationSettings = new SettingsFake();
var movedDefault = new ToolItem { Name = tool.Name, Icon = tool.Icon, Url = tool.Url.ToUpperInvariant(), Category = "Community" };
await migrationSettings.SaveProtectedSettingAsync("SavedTools", new List<ToolItem> { new() { Name = "Custom", Url = "https://example.test", Category = "Tools" } });
await migrationSettings.SaveProtectedSettingAsync("SavedCommunityTools", new List<ToolItem> { movedDefault });
await migrationSettings.SaveProtectedSettingAsync("DeletedDefaultTools", new List<string> { defaults.Tools[4].Url });
var migration = new OpenCommunityToolsViewModel(migrationSettings);
Check(!migration.Tools.Any(t => string.Equals(t.Url, tool.Url, StringComparison.OrdinalIgnoreCase))
    && migration.CommunityTools.Any(t => t.Url == movedDefault.Url), "Default detection across groups is case-insensitive");
Check(!migration.Tools.Any(t => t.Url == defaults.Tools[4].Url), "Previously deleted defaults stay deleted");
Check(migration.Tools.Count == 5 && migration.CommunityTools.Count == 3, "New defaults are still added while moved and deleted defaults are respected");
Check(migration.Tools.Any(t => t.Name == "Custom"), "Custom tools survive default restoration");

var edited = migration.Tools.First(t => t.Name == "Custom");
await migration.UpdateToolAsync(edited, new() { Name = "Edited", Icon = "X", Url = "https://example.test/edited", Category = "Community" });
Check(!migration.Tools.Contains(edited) && migration.CommunityTools.Any(t => t.Name == "Edited"), "The existing category editor remains functional");

var xaml = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "ManageToolsDialog.xaml"));
XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
foreach (string name in new[] { "ToolsGridView", "CommunityToolsGridView" })
{
    var grid = xaml.Descendants().Single(e => (string?)e.Attribute(x + "Name") == name);
    Check((string?)grid.Attribute("CanReorderItems") == "True" && (string?)grid.Attribute("CanDragItems") == "True"
        && (string?)grid.Attribute("AllowDrop") == "True", name + " retains native within-group reordering");
    Check((string?)grid.Attribute("DragItemsStarting") == "Tools_DragItemsStarting" && (string?)grid.Attribute("DragItemsCompleted") == "Tools_DragItemsCompleted"
        && (string?)grid.Attribute("DragOver") == "Tools_DragOver" && (string?)grid.Attribute("Drop") == "Tools_Drop", name + " handles cross-group drag lifecycle");
    Check((string?)grid.Attribute("MinHeight") == "64" && (string?)grid.Attribute("Background") == "Transparent", name + " is still a drop target when empty");
    string moveText = name == "ToolsGridView" ? "Move to Community Tools" : "Move to Tools";
    Check(grid.Descendants().Count(e => (string?)e.Attribute("Text") == moveText && (string?)e.Attribute("Click") == "MoveGroupButton_Click") == 2,
        name + " exposes Move to in both the context menu and More menu");
}
Console.WriteLine($"Verified {checks} tool-group checks using only in-memory settings.");

sealed class SettingsFake : ILocalSettingsService
{
    private readonly Dictionary<string, object?> _values = new();
    public bool HasDeletedDefaults => _values.ContainsKey("DeletedDefaultTools");
    public Task<T?> ReadSettingAsync<T>(string key) => throw new InvalidOperationException("Tools must use protected settings.");
    public Task SaveSettingAsync<T>(string key, T? value) => throw new InvalidOperationException("Tools must use protected settings.");
    public Task<T?> ReadProtectedSettingAsync<T>(string key) => Task.FromResult(_values.TryGetValue(key, out var value) ? (T?)Copy(value) : default);
    public Task SaveProtectedSettingAsync<T>(string key, T? value)
    {
        _values[key] = Copy(value);
        return Task.CompletedTask;
    }
    private static object? Copy(object? value) => value switch
    {
        List<ToolItem> tools => tools.Select(t => new ToolItem { Name = t.Name, Icon = t.Icon, Url = t.Url, Category = t.Category }).ToList(),
        List<string> strings => strings.ToList(),
        null => null,
        _ => throw new InvalidOperationException("Unexpected settings type.")
    };
}
