using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GenPaintsClient.Core;

public sealed class AppSettings
{
    public string Nick { get; set; } = "";
    public string Server { get; set; } = "irc.libera.chat";
    public int Port { get; set; } = 6697;
    public bool UseSsl { get; set; } = true;
    public bool AcceptInvalidCertificates { get; set; }
    public string AutoJoin { get; set; } = "#aerochat";
    public string PersonalMessage { get; set; } = "";
    public string DisplayPicturePath { get; set; }
    public UserStatus Status { get; set; } = UserStatus.Available;
    public bool RememberMe { get; set; } = true;
    public bool RememberPassword { get; set; }
    public bool SignInAutomatically { get; set; }
    public string ProtectedPassword { get; set; }
    public bool PlaySounds { get; set; } = true;
    public bool ShowJoinToasts { get; set; } = true;
    public bool ShowTimestamps { get; set; }
    public List<string> Friends { get; set; } = new();
    public double ListLeft { get; set; } = double.NaN;
    public double ListTop { get; set; } = double.NaN;
    public double ListWidth { get; set; } = 330;
    public double ListHeight { get; set; } = 640;

    private static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GenPaintsClient");
    private static string FilePath => Path.Combine(Dir, "settings.json");

    public static AppSettings Load()
    {
        if (!File.Exists(FilePath)) return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
            // someone hand edited the json and broke it probably. just start fresh
            return new AppSettings();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    // password gets encrypted with DPAPI so its tied to your windows account.
    // if you copy settings.json to another pc the password just wont load (thats the point)
    public string GetPassword()
    {
        if (string.IsNullOrEmpty(ProtectedPassword)) return "";
        try
        {
            var data = ProtectedData.Unprotect(Convert.FromBase64String(ProtectedPassword), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(data);
        }
        catch { return ""; }
    }

    public void SetPassword(string pw)
    {
        if (string.IsNullOrEmpty(pw)) { ProtectedPassword = null; return; }
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(pw), null, DataProtectionScope.CurrentUser);
        ProtectedPassword = Convert.ToBase64String(data);
    }
}
