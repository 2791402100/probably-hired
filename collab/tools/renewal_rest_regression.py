"""Run L1 renewal and overnight regression cases against production method bodies."""
from pathlib import Path
import subprocess
import tempfile

root = Path(__file__).resolve().parents[2] / "src"
renewals = (root / "Operations/WildeClientOperationsService.Returns.cs").read_text(encoding="utf-8-sig")
daily = (root / "LifeSupport/WildeLifeSupportService.Daily.cs").read_text(encoding="utf-8-sig")


def method(source, declaration):
    start = source.index("        " + declaration)
    end = source.index("\n        }", start) + len("\n        }")
    return source[start:end]


renewal_factory = method(renewals, "public static StoreClient CreateRenewalClient(")
on_dismiss = renewal_factory.split("            client.OnDismiss = () =>", 1)[1].split("            };", 1)[0]
source = """
using System;
using System.Collections.Generic;
class Program {
    static StoreClient _activeRenewalClient;
    static string _activeRenewalEmpId;
    const string RenewalWindowId = "renew";
    static bool windowClosed;
    static void CloseRenewalWindowSafely() => windowClosed = true;
    static void DismissClientSafely(StoreClient client) => _activeRenewalClient = null;
    static void ClearWaterDiscomfort(EmployeeContainerData e) {}
    static Dictionary<string,string> ScanInStoreLivingEmployeeContainers() =>
        new() { ["a"] = "broken", ["b"] = "valid" };
    static void Check(bool condition, string name) {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static void Dismiss(StoreClient client, string empId) ON_DISMISS
    static void Main() {
        var save = WildeSaveRepository.Current;
        var a = new EmployeeContainerData { EmployeeId = "a" };
        var b = new EmployeeContainerData { EmployeeId = "b" };
        save.Employees.Add("a", a);
        save.Employees.Add("b", b);
        save.PendingRenewals.Add("a");
        var client = new StoreClient();
        _activeRenewalClient = client;
        _activeRenewalEmpId = "a";
        PlayerStore.Instance.currentClientInstance = client;
        TryConfirmRenewal(a, 7, 10, new StoreClient());
        TryConfirmRenewal(new EmployeeContainerData {EmployeeId="a"}, 7, 10, client);
        Check(PlayerStore.Instance.cash == 25 && save.PendingRenewals.Contains("a"), "stale client and employee ignored");
        Dismiss(client, "a");
        Check(windowClosed && _activeRenewalClient == null && save.PendingRenewals.Contains("a"), "throwing defer notification returns to native dismissal");
        _activeRenewalClient = client;
        TryConfirmRenewal(a, 7, 10, client);
        _activeRenewalClient = client; // simulate a late duplicate callback with the same client
        TryConfirmRenewal(a, 7, 10, client);
        Check(PlayerStore.Instance.cash == 15 && a.ContractDaysRemaining == 7 && !save.PendingRenewals.Contains("a"), "one debit and one renewal");
        RunMorningRefresh();
        Check(a.FatigueDaysRemaining == 2 && b.FatigueDaysRemaining == 2 && a.CareItemsUsedToday == 0 &&
            b.CareItemsUsedToday == 0 && save.LastMorningRefreshSleepDay == 8 &&
            WildeEmployeeContainerService.displayed == 1, "broken first container does not skip second employee or their display");
        RunMorningRefresh();
        Check(a.FatigueDaysRemaining == 2 && b.FatigueDaysRemaining == 2, "same night retry is idempotent");
    }
    METHODS
}
class StoreClient { public StoreClient GetClientBlueprint() => this; }
class Save {
    public Dictionary<string, EmployeeContainerData> Employees = new();
    public HashSet<string> PendingRenewals = new();
    public int LastMorningRefreshSleepDay = -1;
}
static class WildeSaveRepository { public static Save Current = new(); public static void MarkDirty() {} }
class EmployeeContainerData {
    public string EmployeeId, DisplayName;
    public int ContractDaysRemaining, CareItemsUsedToday = 2, FatigueDaysRemaining = 3, AntiFatigueDosesThisCycle;
    public bool RestedWithoutFatigueYesterday, IsDeployed;
    public EmployeeVisualTier VisualTier;
    public HashSet<HealthConditionType> HealthConditions;
    public Dictionary<string,string> ExtensionData;
}
enum EmployeeVisualTier { Normal, Grey_Dead }
enum HealthConditionType { BodyDiscomfort }
static class WildeEmployeeKeys { public const string WaterDiscomfortDays = "day"; }
static class WildeEmployeeContainerService {
    public static int displayed;
    public static void RefreshVisualTier(EmployeeContainerData e) {}
    public static void RefreshContainerLayoutAndVisuals(string item) {
        if (item == "broken") throw new InvalidOperationException();
        displayed++;
    }
}
namespace WildeHumanMod.Api { static class VanillaSecurityBridge { public static int GetCurrentDay() => 8; } }
static class Debug { public static void LogWarning(string s) {} public static void LogError(string s) {} }
class PlayerStore {
    public static bool HasInstance = true;
    public static PlayerStore Instance = new();
    public StoreClient currentClientInstance;
    public int cash = 25;
    public bool HasCredit(int cost) => cash >= cost;
    public int GetCash() => cash;
    public void AddNightLog(string message, string color) {}
}
static class ModHelper { public static void AddCredit(int amount, bool sound) {
    PlayerStore.Instance.cash += amount;
    if (sound) throw new Exception("missing audio");
} }
static class WildeText { public static string Get(string key, params object[] args) => key; }
static class WildeToast { public static void Show(string s, RenderHandler.ColorPalette c) => throw new Exception("missing UI"); }
static class RenderHandler { public enum ColorPalette { LightOrange } }
class CustomUIManager {
    public static CustomUIManager Instance;
    public CustomUIManager GetElement(string a, string b) => null;
    public void SetText(string s) {}
}
static class ModEntry { public const string ModDisplayName = "test"; }
"""
body = "\n".join([method(renewals, "private static bool IsCurrentRenewal("),
                  method(renewals, "private static void TryConfirmRenewal("),
                  method(daily, "public static void RunMorningRefresh(")])
with tempfile.TemporaryDirectory(prefix="renewal-regression-") as tmp:
    project = Path(tmp)
    (project / "Program.cs").write_text(source.replace("ON_DISMISS", on_dismiss + "}").replace("METHODS", body), encoding="utf-8")
    (project / "Test.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><NoWarn>CS0649;CS0414</NoWarn></PropertyGroup></Project>')
    subprocess.run(["dotnet", "run", "--project", str(project / "Test.csproj")], check=True)
