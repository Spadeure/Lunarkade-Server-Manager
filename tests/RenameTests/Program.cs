using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using DayZServerManager.Services;

// Chaque vérification affiche OK ou ÉCHEC ; le programme renvoie 1 s'il y a au moins un échec.
int failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "OK     " : "ÉCHEC  ") + what);
    if (!ok) failures++;
}

static string Release(string tag, params string[] assets) =>
    "{\"tag_name\":\"" + tag + "\",\"body\":\"notes\",\"published_at\":\"2026-12-24T10:00:00Z\",\"assets\":[" +
    string.Join(",", assets.Select(a => "{\"name\":\"" + a + "\",\"browser_download_url\":\"https://exemple/" + a + "\",\"size\":5000000}")) +
    "]}";

// ===== 1. Reprise du dossier de réglages =====
var appData = Path.Combine(Path.GetTempPath(), "test-renommage-" + Guid.NewGuid().ToString("N"));
var legacy = Path.Combine(appData, "DayZServerManager");
Directory.CreateDirectory(Path.Combine(legacy, "sous-dossier"));
File.WriteAllText(Path.Combine(legacy, "settings.json"), "{\"ServerFolder\":\"D:\\\\MonServeur\"}");
File.WriteAllText(Path.Combine(legacy, "erreurs.log"), "ancien journal");
File.WriteAllText(Path.Combine(legacy, "sous-dossier", "fichier.txt"), "contenu");

var folder = AppSettings.PrepareDataFolder(appData);
Check(folder == Path.Combine(appData, "Lunarkade Server Manager"), "le nouveau dossier s'appelle « Lunarkade Server Manager »");
Check(File.ReadAllText(Path.Combine(folder, "settings.json")).Contains("MonServeur"), "les réglages sont recopiés");
Check(File.Exists(Path.Combine(folder, "erreurs.log")), "le journal est recopié");
Check(File.Exists(Path.Combine(folder, "sous-dossier", "fichier.txt")), "les sous-dossiers sont recopiés");
Check(File.Exists(Path.Combine(legacy, "settings.json")), "l'ancien dossier est gardé par sécurité");
Check(!Directory.Exists(folder + ".copie"), "aucun dossier temporaire ne reste");

File.WriteAllText(Path.Combine(legacy, "settings.json"), "{\"ServerFolder\":\"X:\\\\Autre\"}");
AppSettings.PrepareDataFolder(appData);
Check(File.ReadAllText(Path.Combine(folder, "settings.json")).Contains("MonServeur"), "au lancement suivant, le nouveau dossier n'est pas écrasé");

var fresh = Path.Combine(Path.GetTempPath(), "test-neuf-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(fresh);
Check(AppSettings.PrepareDataFolder(fresh) == Path.Combine(fresh, "Lunarkade Server Manager"), "nouvelle installation : nouveau dossier directement");

// Le vrai dossier %AppData% (préparé par le workflow avec d'anciens réglages).
Check(AppSettings.DataFolder.EndsWith("Lunarkade Server Manager"), "le vrai dossier de réglages est le nouveau");
Check(AppSettings.Current.ServerFolder == @"C:\ServeurTest", "les vrais anciens réglages sont relus : " + AppSettings.Current.ServerFolder);

// ===== 2. Fichier de mise à jour choisi par la nouvelle version =====
var both = UpdateService.ParseReleases("[" + Release("v1.0.40", "LunarkadeServerManager.exe", "DayZServerManager.exe") + "]");
Check(both.Count == 1 && both[0].DownloadUrl.EndsWith("/LunarkadeServerManager.exe"), "nouvelle version : prend LunarkadeServerManager.exe");
var reversed = UpdateService.ParseReleases("[" + Release("v1.0.40", "DayZServerManager.exe", "LunarkadeServerManager.exe") + "]");
Check(reversed[0].DownloadUrl.EndsWith("/LunarkadeServerManager.exe"), "nouvelle version : prend le nouveau nom quel que soit l'ordre");
var old = UpdateService.ParseReleases("[" + Release("v1.0.27", "DayZServerManager.exe") + "]");
Check(old[0].DownloadUrl.EndsWith("/DayZServerManager.exe"), "nouvelle version : sait encore lire les anciennes versions (retour en arrière)");

// ===== 3. Fichier de mise à jour choisi par une ANCIENNE version (code de la branche main) =====
var oldType = Type.GetType("OldVersion.UpdateService");
if (oldType == null)
{
    Check(false, "code de l'ancienne version introuvable (OldUpdateService.g.cs)");
}
else
{
    var parse = oldType.GetMethod("ParseRelease", BindingFlags.NonPublic | BindingFlags.Static)!;
    using var doc = JsonDocument.Parse(Release("v1.0.40", "LunarkadeServerManager.exe", "DayZServerManager.exe"));
    dynamic? r = parse.Invoke(null, new object[] { doc.RootElement });
    string url = r?.DownloadUrl ?? "";
    Check(url.EndsWith("/DayZServerManager.exe"), "ancienne version : trouve la copie DayZServerManager.exe dans une nouvelle version");
    Check(oldType.GetField("ReleasesUrl", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is string u && u.Contains("Stryxhost-Manager"),
        "ancienne version : elle cherche bien à l'ancienne adresse du dépôt (redirigée par GitHub après renommage)");
}

// ===== 4. Tâche de lancement avec Windows =====
static int Schtasks(string args)
{
    using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
    p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit();
    return p.ExitCode;
}
Schtasks("/Delete /TN \"Lunarkade Server Manager\" /F");
Check(Schtasks("/Create /TN \"Stryxhost Manager\" /TR notepad.exe /SC ONLOGON /RL HIGHEST /F") == 0, "ancienne tâche de démarrage créée pour le test");
StartupService.MigrateLegacyTask();
Check(StartupService.IsEnabled(), "la tâche au nouveau nom existe");
Check(Schtasks("/Query /TN \"Stryxhost Manager\"") != 0, "l'ancienne tâche est supprimée");
StartupService.MigrateLegacyTask();
Check(StartupService.IsEnabled(), "relancer la reprise ne casse rien");
StartupService.Disable();
StartupService.MigrateLegacyTask();
Check(!StartupService.IsEnabled(), "sans ancienne tâche, rien n'est activé tout seul");

Console.WriteLine(failures == 0 ? "\nTOUS LES TESTS SONT OK" : $"\n{failures} ÉCHEC(S)");
return failures == 0 ? 0 : 1;
