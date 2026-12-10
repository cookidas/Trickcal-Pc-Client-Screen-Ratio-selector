using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace GpgRatioLauncher;

[DataContract]
public sealed class LauncherSettings
{
    [DataMember]
    public string LaunchUri { get; set; } = "googleplaygames://launch/?id=com.epidgames.trickcalrevive";

    [DataMember]
    public string? TargetMonitorDevice { get; set; }

    [DataMember]
    public int SelectedWidth { get; set; } = 2560;

    [DataMember]
    public int SelectedHeight { get; set; } = 1440;

    [DataMember]
    public double RestoreDelaySeconds { get; set; } = 1.5;

    [DataMember]
    public int TimeoutSeconds { get; set; } = 45;

    private static string SettingsPath =>
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");

    public static LauncherSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                using var fs = File.OpenRead(SettingsPath);
                var serializer = new DataContractJsonSerializer(typeof(LauncherSettings));
                if (serializer.ReadObject(fs) is LauncherSettings loaded)
                {
                    if (string.IsNullOrWhiteSpace(loaded.LaunchUri))
                    {
                        loaded.LaunchUri = "googleplaygames://launch/?id=com.epidgames.trickcalrevive";
                    }
                    loaded.RestoreDelaySeconds = Clamp(loaded.RestoreDelaySeconds, 0.5, 15.0);
                    loaded.TimeoutSeconds = Clamp(loaded.TimeoutSeconds, 10, 180);
                    return loaded;
                }
            }
        }
        catch
        {
            // Ignore malformed settings and fall back to defaults
        }

        return new LauncherSettings();
    }

    public void Save()
    {
        try
        {
            using var ms = new MemoryStream();
            var serializer = new DataContractJsonSerializer(typeof(LauncherSettings));
            serializer.WriteObject(ms, this);
            File.WriteAllText(SettingsPath, Encoding.UTF8.GetString(ms.ToArray()), Encoding.UTF8);
        }
        catch
        {
            // Best-effort persistence
        }
    }

    public static double Clamp(double value, double min, double max) =>
        value < min ? min : (value > max ? max : value);

    public static int Clamp(int value, int min, int max) =>
        value < min ? min : (value > max ? max : value);
}
