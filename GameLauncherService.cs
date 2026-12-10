using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GpgRatioLauncher;

public sealed class LaunchResult
{
    public bool Success { get; }
    public string Summary { get; }

    public LaunchResult(bool success, string summary)
    {
        Success = success;
        Summary = summary;
    }
}

public sealed class GameLauncherService
{
    private static readonly Regex DisplaySizeRegex = new(
        @"""displaySize""\s*:\s*\{\s*""width""\s*:\s*(\d+)\s*,\s*""height""\s*:\s*(\d+)\s*\}",
        RegexOptions.Compiled);

    private static readonly Regex PackageIdRegex = new(
        @"[?&]id=([^&\s]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string ServiceLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Google", "Play Games", "Logs", "Service.log");

    public static string? ExtractPackageId(string uri)
    {
        var match = PackageIdRegex.Match(uri);
        return match.Success ? Uri.UnescapeDataString(match.Groups[1].Value) : null;
    }

    public async Task<LaunchResult> LaunchWithResolutionAsync(
        string monitorDeviceName,
        DisplayModeOption targetMode,
        string launchUri,
        double restoreDelaySeconds,
        int timeoutSeconds,
        Action<string> onLog,
        Action<string> onStatus,
        CancellationToken ct)
    {
        string? packageId = ExtractPackageId(launchUri);
        string logPath = ServiceLogPath;

        if (!DisplayManager.TryGetCurrentMode(monitorDeviceName, out var currentMode))
        {
            return new LaunchResult(false, $"모니터({monitorDeviceName}) 정보를 읽지 못했습니다.");
        }

        bool needsResolutionSwitch =
            currentMode.dmPelsWidth != targetMode.Width ||
            currentMode.dmPelsHeight != targetMode.Height;

        if (!needsResolutionSwitch)
        {
            onStatus("현재 해상도와 동일 — 바로 실행 중...");
            onLog($"현재 모니터가 이미 {targetMode.Width}×{targetMode.Height} ({targetMode.RatioGroup}) 상태입니다. 해상도 변경 없이 바로 실행합니다.");
            LaunchUriShell(launchUri);
            onLog($"실행 URI 호출 완료: {launchUri}");
            return new LaunchResult(true, $"{targetMode.RatioGroup} ({targetMode.Width}×{targetMode.Height})로 바로 실행했습니다.");
        }

        long logOffset = GetFileLengthSafe(logPath);
        DisplayManager.DEVMODE? originalMode = null;
        bool switched = false;

        try
        {
            onStatus($"해상도 변경 중 ({targetMode.Width}×{targetMode.Height})...");
            onLog($"원래 해상도 저장: {currentMode.dmPelsWidth}×{currentMode.dmPelsHeight} @{currentMode.dmDisplayFrequency}Hz");

            var switchResult = DisplayManager.SwitchResolutionTemporary(monitorDeviceName, targetMode.Width, targetMode.Height);
            if (!switchResult.Success)
            {
                onLog($"[오류] {switchResult.Message}");
                return new LaunchResult(false, switchResult.Message);
            }

            originalMode = switchResult.OriginalMode;
            switched = true;
            onLog(switchResult.Message);

            // Let Windows broadcast WM_DISPLAYCHANGE before Play Games reads monitor metrics
            await Task.Delay(450, ct);

            onStatus("게임 실행 요청 중...");
            onLog($"바로가기 실행: {launchUri}");
            LaunchUriShell(launchUri);

            bool displayAdded = false;
            bool windowReady = false;
            string? detectedGuestSize = null;
            DateTime displayAddedUtc = default;

            var sw = Stopwatch.StartNew();
            var sbPending = new StringBuilder();

            onLog("Google Play Games Service.log에서 가상 디스플레이 생성을 감지 대기 중...");
            if (!File.Exists(logPath))
            {
                onLog($"[안내] Service.log를 아직 찾지 못했습니다 ({logPath}). 로그 생성 또는 타임아웃까지 대기합니다.");
            }

            while (sw.Elapsed.TotalSeconds < timeoutSeconds)
            {
                ct.ThrowIfCancellationRequested();

                string newText = ReadAppendedText(logPath, ref logOffset);
                if (!string.IsNullOrEmpty(newText))
                {
                    sbPending.Append(newText);
                    var lines = ExtractCompleteLines(sbPending);
                    foreach (string line in lines)
                    {
                        if (!displayAdded &&
                            line.IndexOf("EmulatorSurfaceScope: adding android display with settings:", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            displayAdded = true;
                            displayAddedUtc = DateTime.UtcNow;

                            var m = DisplaySizeRegex.Match(line);
                            if (m.Success)
                            {
                                detectedGuestSize = $"{m.Groups[1].Value}×{m.Groups[2].Value}";
                                onLog($"Android 디스플레이 생성 감지됨 → {detectedGuestSize}");
                            }
                            else
                            {
                                onLog("Android 디스플레이 생성 감지됨!");
                            }
                        }

                        if (displayAdded &&
                            !string.IsNullOrEmpty(packageId) &&
                            line.IndexOf($"launching {packageId}", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            onLog($"게임 세션 시작 감지됨 ({packageId})");
                        }

                        if (displayAdded &&
                            line.IndexOf("EmulatorSurfaceScope: informing overlay that surface window mode", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            windowReady = true;
                            onLog("게임 창 표시(오버레이 동기화) 감지됨!");
                        }
                    }
                }

                if (displayAdded)
                {
                    double sinceAdded = (DateTime.UtcNow - displayAddedUtc).TotalSeconds;
                    if (windowReady)
                    {
                        onStatus($"게임 창 준비 완료 — {restoreDelaySeconds:0.0}초 후 해상도 복구...");
                        await Task.Delay(TimeSpan.FromSeconds(restoreDelaySeconds), ct);
                        break;
                    }

                    double fallbackWait = Math.Max(restoreDelaySeconds + 3.0, 4.0);
                    onStatus($"디스플레이 감지됨({detectedGuestSize ?? targetMode.ResolutionText}) — 창 안정화 대기 ({sinceAdded:0.0}/{fallbackWait:0.0}초)");
                    if (sinceAdded >= fallbackWait)
                    {
                        onLog("창 안정화 대기 시간이 완료되어 원래 해상도로 복구합니다.");
                        break;
                    }
                }
                else
                {
                    onStatus($"게임 디스플레이 생성 대기 중... ({(int)sw.Elapsed.TotalSeconds}/{timeoutSeconds}초)");
                }

                await Task.Delay(200, ct);
            }

            if (!displayAdded)
            {
                onLog($"[안내] {timeoutSeconds}초 동안 새 디스플레이 생성이 감지되지 않아 원래 해상도로 복구합니다. (게임이 이미 켜져 있었다면 종료 후 다시 실행해 주세요.)");
                return new LaunchResult(false, "새 게임 세션 디스플레이 생성이 감지되지 않아 원래 해상도로 복구했습니다.");
            }

            string sizeSummary = detectedGuestSize is not null
                ? $"{targetMode.RatioGroup} (Android {detectedGuestSize})"
                : $"{targetMode.RatioGroup} ({targetMode.Width}×{targetMode.Height})";

            return new LaunchResult(true, $"{sizeSummary}로 실행 완료! 원래 해상도로 복구되었습니다.");
        }
        catch (OperationCanceledException)
        {
            onLog("사용자 요청으로 대기를 취소하고 원래 해상도로 복구합니다.");
            return new LaunchResult(false, "취소되어 원래 해상도로 복구했습니다.");
        }
        finally
        {
            if (switched)
            {
                onStatus("원래 해상도로 복구 중...");
                var restore = DisplayManager.RestoreOriginalResolution(monitorDeviceName, originalMode);
                onLog(restore.Message);
            }
        }
    }

    private static void LaunchUriShell(string uri)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = uri,
            UseShellExecute = true
        });
    }

    private static long GetFileLengthSafe(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            return fi.Exists ? fi.Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static string ReadAppendedText(string path, ref long offset)
    {
        try
        {
            if (!File.Exists(path))
            {
                return string.Empty;
            }

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < offset)
            {
                // Log rotated or recreated
                offset = 0;
            }

            if (fs.Length == offset)
            {
                return string.Empty;
            }

            fs.Seek(offset, SeekOrigin.Begin);
            int toRead = (int)Math.Min(fs.Length - offset, 256 * 1024);
            byte[] buffer = new byte[toRead];
            int read = fs.Read(buffer, 0, toRead);
            offset += read;

            return Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static List<string> ExtractCompleteLines(StringBuilder sb)
    {
        var result = new List<string>();
        string text = sb.ToString();
        int lastNewLine = text.LastIndexOf('\n');
        if (lastNewLine < 0)
        {
            return result;
        }

        string complete = text.Substring(0, lastNewLine + 1);
        sb.Remove(0, lastNewLine + 1);

        foreach (string raw in complete.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (!string.IsNullOrEmpty(line))
            {
                result.Add(line);
            }
        }

        return result;
    }
}
