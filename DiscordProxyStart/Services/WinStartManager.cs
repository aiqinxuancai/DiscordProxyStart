using DiscordProxyStart.Services;
using DiscordProxyStart.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace DiscordProxyStart.Servers
{
    internal class WinStartManager
    {
        private const string ManagedUdpPayloadFileName = "dps_udp_payload.bin";
        private const int MaxUdpPayloadBytes = 1200;
        private const int MaxUpdaterActiveWaitMs = 10 * 60 * 1000;

        private sealed class UdpSyncSnapshot
        {
            public bool HasConfigFile { get; init; }
            public string Mode { get; init; } = "auto";
            public string DecoyCount { get; init; } = "1";
            public byte[] ManagedPayloadBytes { get; init; }
            public bool ExplicitPayloadMissing { get; init; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int MultiByteToWideChar(
            uint codePage,
            uint dwFlags,
            byte[] lpMultiByteStr,
            int cbMultiByte,
            [Out] char[] lpWideCharStr,
            int cchWideChar);

        public static void Start()
        {
            var iniPath = Path.Combine(AppContext.BaseDirectory, "Config.ini");
            IniFile ini = new IniFile(iniPath);

            // 优先使用 Config.ini 中的 Path（自动剥离外层引号），否则自动探测
            var setupPath = SetupPathHelper.GetInstallPath("Discord");
            if (File.Exists(iniPath))
            {
                var customPath = StripBalancedQuotes(ini.GetValue("Config", "Path"));
                if (!string.IsNullOrWhiteSpace(customPath))
                {
                    setupPath = customPath;
                }
            }

            if (string.IsNullOrWhiteSpace(setupPath) || !Directory.Exists(setupPath))
            {
                // 未找到常规安装目录时，回退尝试通过 shell 命令探测便携版 Discord.exe
                var exePath = SetupPathHelper.GetDiscordExePath("Discord");
                if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                {
                    PortableStart(exePath);
                    return;
                }

                var msgKey = string.IsNullOrWhiteSpace(setupPath) ? "DiscordNotFound1" : "DiscordNotFound2";
                ShowError(LocalizationManager.Instance.GetString("Error"), LocalizationManager.Instance.GetString(msgKey));
                return;
            }

            // 常规安装目录（含 Update.exe）优先走 NormalStart；若无 Update.exe 但含 app-*/Discord.exe 则回退 PortableStart
            if (File.Exists(Path.Combine(setupPath, "Update.exe")))
            {
                NormalStart(setupPath);
            }
            else
            {
                var appInfo = GetAppPath(setupPath);
                var portableExeName = !string.IsNullOrEmpty(appInfo.lastVersionPath) ? GetPathDiscordName(appInfo.lastVersionPath) : string.Empty;
                var portableExePath = !string.IsNullOrEmpty(portableExeName) ? Path.Combine(appInfo.lastVersionPath, portableExeName) : string.Empty;
                if (!string.IsNullOrEmpty(portableExePath) && File.Exists(portableExePath))
                {
                    PortableStart(portableExePath);
                }
                else
                {
                    ShowError(LocalizationManager.Instance.GetString("Error"), LocalizationManager.Instance.GetString("UpdateExeNotFound"));
                }
            }
        }

        /// <summary>
        /// 绿色版启动
        /// </summary>
        private static void PortableStart(string exePath)
        {
            try
            {
                var setupPath = Path.GetDirectoryName(Path.GetDirectoryName(exePath));
                SimpleLogger.Instance.Info("正在准备启动...");
                var appPath = GetAppPath(setupPath);
                var proxy = GetProxy();
                var appPathFirst = appPath.lastVersionPath;
                var copyResult = CopyVersionDll(setupPath, appPathFirst);

                if (!string.IsNullOrEmpty(proxy) && copyResult && Directory.Exists(appPathFirst))
                {
                    SimpleLogger.Instance.Info($"启动进程...{exePath}");

                    var cmd = $@"--proxy-server={proxy} --user-data-dir={Path.Combine(setupPath, "data")}";
                    SimpleLogger.Instance.Info($"启动进程参数...{cmd}");
                    var process = new Process();
                    process.StartInfo.FileName = exePath;
                    process.StartInfo.Arguments = cmd;
                    process.StartInfo.WorkingDirectory = appPathFirst;
                    ApplyProxyEnvironment(process.StartInfo, proxy);
                    process.Start();

                    WaitUpdater(setupPath);
                }
                else
                {
                    ShowError("Error", $"{exePath}\n{proxy}\n{copyResult}\n{appPathFirst}\n{setupPath}");
                }
            }
            catch (Exception ex)
            {
                ShowError("Error#1", ex.Message);
            }
        }

        private static void NormalStart(string setupPath)
        {
            var updatePath = Path.Combine(setupPath, "Update.exe");

            if (!File.Exists(updatePath))
            {
                ShowError(LocalizationManager.Instance.GetString("Error"), LocalizationManager.Instance.GetString("UpdateExeNotFound"));
                return;
            }

            try
            {
                SimpleLogger.Instance.Info("正在准备启动...");
                var appPaths = GetAppPath(setupPath);
                var proxy = GetProxy();
                var appPath = appPaths.lastVersionPath;
                var copyResult = CopyVersionDll(setupPath, appPath);

                if (!string.IsNullOrEmpty(proxy) && copyResult && Directory.Exists(appPath))
                {
                    var discordExeName = GetPathDiscordName(appPath);
                    if (string.IsNullOrEmpty(discordExeName))
                    {
                        ShowError(LocalizationManager.Instance.GetString("Error"), LocalizationManager.Instance.GetString("DiscordNotFound2"));
                        return;
                    }

                    SimpleLogger.Instance.Info($"启动进程 {updatePath} ...");
                    var process = new Process();
                    process.StartInfo.FileName = updatePath;
                    process.StartInfo.Arguments = $"--processStart {discordExeName} --a=--proxy-server={proxy}";
                    process.StartInfo.WorkingDirectory = appPath;
                    ApplyProxyEnvironment(process.StartInfo, proxy);
                    process.Start();

                    WaitUpdater(setupPath);
                }
                else if (!copyResult)
                {
                    ShowError("Error#2", $"Failed to deploy version.dll / proxy.ini to {appPath}");
                }
            }
            catch (Exception ex)
            {
                ShowError("Error#2", ex.Message);
            }
        }

        private static void WaitUpdater(string setupPath)
        {
            SimpleLogger.Instance.Info("等待更新UI");

            int fullWaitCount = 0;
            while (User32.FindWindow("Chrome_WidgetWin_1", "Discord Updater") == 0)
            {
                Task.Delay(100).Wait();
                fullWaitCount += 100;
                if (fullWaitCount > 30 * 1000)
                {
                    return;
                }
            }

            SimpleLogger.Instance.Info("[Discord Updater]已创建，准备释放DLL文件");

            var activeSw = Stopwatch.StartNew();
            while (User32.FindWindow("Chrome_WidgetWin_1", "Discord Updater") > 0)
            {
                CopyVersionDll(setupPath, null);
                if (activeSw.ElapsedMilliseconds >= MaxUpdaterActiveWaitMs)
                {
                    SimpleLogger.Instance.Info("[Discord Updater]轮询达到上限时间，结束监控");
                    break;
                }
                Task.Delay(100).Wait();
            }

            // 更新窗口关闭后再执行一次最终对账，避免关闭前最后 100ms 新生成的 app-* 目录漏同步
            CopyVersionDll(setupPath, null);
            SimpleLogger.Instance.Info("[Discord Updater]已销毁");
        }

        private static string GetProxy()
        {
            var iniPath = Path.Combine(AppContext.BaseDirectory, "Config.ini");
            IniFile ini = new IniFile(iniPath);

            if (!File.Exists(iniPath))
            {
                var firstIni = """
                    [Config]
                    # 代理地址，支持 http / socks / socks5（支持认证格式 socks5://user:password@127.0.0.1:10808）
                    Proxy=
                    # 可选：包含 Update.exe 和 app-1.0.xxxx 的那一层目录（不要填到 app-1.0.xxxx）
                    #Path=C:\Users\你的用户名\AppData\Local\Discord

                    [UDP]
                    # 语音频道 UDP 模式：auto（默认）/ socks5 / dpi / off
                    Mode=auto
                    DecoyCount=1
                    #PayloadFile=udp_payload.bin
                    """;
                File.WriteAllText(iniPath, firstIni, new UTF8Encoding(false));

                throw new Exception(LocalizationManager.Instance.GetString("ConfigNotFound"));
            }

            var proxy = StripBalancedQuotes(ini.GetValue("Config", "Proxy"));

            if (string.IsNullOrEmpty(proxy))
            {
                throw new Exception(LocalizationManager.Instance.GetString("ProxyNotSet"));
            }

            // 兼容 README 中 socks:// 写法：Discord 1.0.9273+ 的 updater.node 与 version.dll 仅识别 socks5://
            if (proxy.StartsWith("socks://", StringComparison.OrdinalIgnoreCase))
            {
                proxy = "socks5://" + proxy.Substring("socks://".Length);
            }

            ProxyParser proxyParser = ProxyParser.Parse(proxy);

            // 带账号密码的代理通过内置 gost 在本地建立免密 HTTP 中转
            if (proxyParser.RequiresAuthentication)
            {
                try
                {
                    var port = GostManager.Instance.StartProxy(proxy);
                    return $"http://127.0.0.1:{port}";
                }
                catch (Exception ex)
                {
                    SimpleLogger.Instance.Error(ex);
                    throw new Exception($"启动本地认证代理中转(gost)失败: {ex.Message}", ex);
                }
            }

            return proxy;
        }

        /// <summary>
        /// 为子进程注入代理环境变量以兼容 Discord 1.0.9273+ 的 Rust 更新器（updater.node）。
        /// </summary>
        private static void ApplyProxyEnvironment(ProcessStartInfo startInfo, string proxy)
        {
            if (string.IsNullOrWhiteSpace(proxy))
            {
                return;
            }

            var value = StripBalancedQuotes(proxy);
            if (value.Length == 0)
            {
                return;
            }

            startInfo.UseShellExecute = false;
            startInfo.Environment.Remove("REQUEST_METHOD");

            foreach (var name in new[] { "ALL_PROXY", "HTTP_PROXY", "HTTPS_PROXY" })
            {
                startInfo.Environment.Remove(name);
                startInfo.Environment[name] = value;
            }

            SimpleLogger.Instance.Info($"[ProxyEnv]已注入代理环境变量 {value}");
        }

        private static (List<string> allPaths, string lastVersionPath) GetAppPath(string setupPath)
        {
            var subDirs = Directory.GetDirectories(setupPath);
            List<string> paths = new List<string>();
            Version lastVersion = new Version(0, 0, 0, 0);
            string lastPath = "";

            foreach (var subDir in subDirs)
            {
                var dirName = Path.GetFileName(subDir);
                if (dirName.StartsWith("app-", StringComparison.OrdinalIgnoreCase))
                {
                    var verStr = dirName.Substring(4);
                    if (Version.TryParse(verStr, out var version))
                    {
                        paths.Add(subDir);
                        // 仅从包含有效 Discord 可执行文件的目录中选择最新启动目标
                        if (!string.IsNullOrEmpty(GetPathDiscordName(subDir)) && version > lastVersion)
                        {
                            lastVersion = version;
                            lastPath = subDir;
                        }
                    }
                }
            }

            return (paths, lastPath);
        }

        private static string GetPathDiscordName(string path)
        {
            if (File.Exists(Path.Combine(path, "Discord.exe")))
            {
                return "Discord.exe";
            }
            if (File.Exists(Path.Combine(path, "DiscordCanary.exe")))
            {
                return "DiscordCanary.exe";
            }
            if (File.Exists(Path.Combine(path, "DiscordPTB.exe")))
            {
                return "DiscordPTB.exe";
            }
            return string.Empty;
        }

        /// <summary>
        /// 获取 Discord 目录下所有 app-* 目录并同步 version.dll 及 [UDP] 配置。
        /// 若指定了 requiredTargetDir，则要求该启动目标目录的 DLL 与配置同步均成功。
        /// </summary>
        private static bool CopyVersionDll(string setupPath, string requiredTargetDir)
        {
            var appPath = GetAppPath(setupPath);
            var udpSnapshot = LoadUdpSyncSnapshot();
            var sourceDllCache = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            int successCount = 0;
            bool requiredTargetOk = string.IsNullOrEmpty(requiredTargetDir);

            foreach (var path in appPath.allPaths)
            {
                try
                {
                    var discordExeName = GetPathDiscordName(path);
                    if (string.IsNullOrEmpty(discordExeName))
                    {
                        continue;
                    }

                    var discordExePath = Path.Combine(path, discordExeName);
                    var exeMachineType = PEUtils.GetExecutableMachineType(discordExePath);
                    var targetDllPath = Path.Combine(path, "version.dll");
                    var dllFilePath = (exeMachineType == PEUtils.MachineType.IMAGE_FILE_MACHINE_AMD64)
                        ? Path.Combine(AppContext.BaseDirectory, "x64", "version.dll")
                        : Path.Combine(AppContext.BaseDirectory, "x86", "version.dll");

                    if (!File.Exists(dllFilePath))
                    {
                        throw new FileNotFoundException(LocalizationManager.Instance.GetString("DllNotFound", dllFilePath));
                    }
                    if (!File.Exists(discordExePath))
                    {
                        throw new FileNotFoundException(LocalizationManager.Instance.GetString("DiscordExeNotFound", discordExePath));
                    }

                    if (!sourceDllCache.TryGetValue(dllFilePath, out var srcDllBytes))
                    {
                        srcDllBytes = File.ReadAllBytes(dllFilePath);
                        sourceDllCache[dllFilePath] = srcDllBytes;
                    }

                    bool needCopyDll = true;
                    if (File.Exists(targetDllPath))
                    {
                        try
                        {
                            var dstBytes = File.ReadAllBytes(targetDllPath);
                            if (dstBytes.Length == srcDllBytes.Length && dstBytes.SequenceEqual(srcDllBytes))
                            {
                                needCopyDll = false;
                            }
                        }
                        catch
                        {
                            needCopyDll = true;
                        }
                    }

                    if (needCopyDll)
                    {
                        SimpleLogger.Instance.Info($"[CopyVersionDll]正在复制DLL文件 {dllFilePath} -> {targetDllPath}");
                        File.Copy(dllFilePath, targetDllPath, true);
                    }

                    bool udpSynced = SyncUdpConfigToAppDir(path, udpSnapshot);
                    if (udpSynced)
                    {
                        successCount++;
                        if (!string.IsNullOrEmpty(requiredTargetDir) &&
                            string.Equals(Path.GetFullPath(path), Path.GetFullPath(requiredTargetDir), StringComparison.OrdinalIgnoreCase))
                        {
                            requiredTargetOk = true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    SimpleLogger.Instance.Error(ex);
                }
            }

            return requiredTargetOk && successCount > 0;
        }

        private static string StripBalancedQuotes(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var s = raw.Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"')
            {
                s = s.Substring(1, s.Length - 2).Trim();
            }
            return s;
        }

        private static string StripInlineCommentForSimpleValue(string raw)
        {
            var s = StripBalancedQuotes(raw);
            if (s.Length == 0) return string.Empty;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == ';' || s[i] == '#')
                {
                    s = s.Substring(0, i).Trim();
                    break;
                }
            }
            return StripBalancedQuotes(s);
        }

        private static string StripInlineCommentForPath(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var s = raw.Trim();
            if (s.StartsWith("\""))
            {
                int closing = s.IndexOf('"', 1);
                if (closing > 0)
                {
                    return s.Substring(1, closing - 1).Trim();
                }
            }
            // 未加引号时仅将空白后的 ; 或 # 视为行内注释，避免误截断含 # 的路径
            for (int i = 1; i < s.Length; i++)
            {
                if ((s[i] == ';' || s[i] == '#') && char.IsWhiteSpace(s[i - 1]))
                {
                    return s.Substring(0, i).Trim();
                }
            }
            return s;
        }

        private static UdpSyncSnapshot LoadUdpSyncSnapshot()
        {
            var baseDir = AppContext.BaseDirectory;
            var configIniPath = Path.Combine(baseDir, "Config.ini");
            if (!File.Exists(configIniPath))
            {
                return new UdpSyncSnapshot { HasConfigFile = false };
            }

            var ini = new IniFile(configIniPath);

            var rawMode = StripInlineCommentForSimpleValue(ini.GetValue("UDP", "Mode", "auto")).ToLowerInvariant();
            string mode = rawMode switch
            {
                "" => "auto",
                "auto" => "auto",
                "socks" or "socks5" => "socks5",
                "dpi" or "preamble" or "direct_dpi" => "dpi",
                "off" or "none" or "direct" or "disabled" or "0" => "off",
                _ => "auto"
            };
            if (!string.IsNullOrEmpty(rawMode) && rawMode != mode &&
                rawMode != "socks" && rawMode != "preamble" && rawMode != "direct_dpi" &&
                rawMode != "none" && rawMode != "direct" && rawMode != "disabled" && rawMode != "0")
            {
                SimpleLogger.Instance.Info($"[UDP] Config.ini 中存在无法识别的 Mode='{rawMode}'，已回退为 auto");
            }

            var rawDecoy = StripInlineCommentForSimpleValue(ini.GetValue("UDP", "DecoyCount", "1"));
            int decoyVal = 1;
            if (!string.IsNullOrEmpty(rawDecoy))
            {
                if (int.TryParse(rawDecoy, out var parsed))
                {
                    decoyVal = Math.Clamp(parsed, 0, 8);
                }
                else
                {
                    SimpleLogger.Instance.Info($"[UDP] Config.ini 中 DecoyCount='{rawDecoy}' 无效，已回退为 1");
                }
            }

            var configuredPayload = StripInlineCommentForPath(ini.GetValue("UDP", "PayloadFile", ""));
            string srcPayloadPath = null;
            bool explicitPayloadMissing = false;

            if (!string.IsNullOrWhiteSpace(configuredPayload))
            {
                // 相对路径统一以启动器目录为基准，避免源文件缺失时误指 app-* 目录下的旧文件
                srcPayloadPath = Path.IsPathRooted(configuredPayload)
                    ? configuredPayload
                    : Path.Combine(baseDir, configuredPayload);

                if (!File.Exists(srcPayloadPath))
                {
                    SimpleLogger.Instance.Info($"[UDP] 找不到指定的 PayloadFile: {srcPayloadPath}，跳过前导包同步");
                    srcPayloadPath = null;
                    explicitPayloadMissing = true;
                }
            }
            else
            {
                var defaultPayload = Path.Combine(baseDir, "udp_payload.bin");
                if (File.Exists(defaultPayload))
                {
                    srcPayloadPath = defaultPayload;
                }
            }

            byte[] payloadBytes = null;
            if (!string.IsNullOrEmpty(srcPayloadPath))
            {
                try
                {
                    using var fs = new FileStream(srcPayloadPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    int toRead = (int)Math.Min(fs.Length, MaxUdpPayloadBytes);
                    if (toRead > 0)
                    {
                        payloadBytes = new byte[toRead];
                        int offset = 0;
                        while (offset < toRead)
                        {
                            int n = fs.Read(payloadBytes, offset, toRead - offset);
                            if (n <= 0) break;
                            offset += n;
                        }
                        if (offset < toRead)
                        {
                            Array.Resize(ref payloadBytes, offset);
                        }
                    }
                }
                catch (Exception ex)
                {
                    SimpleLogger.Instance.Error(ex);
                    payloadBytes = null;
                }
            }

            return new UdpSyncSnapshot
            {
                HasConfigFile = true,
                Mode = mode,
                DecoyCount = decoyVal.ToString(),
                ManagedPayloadBytes = payloadBytes,
                ExplicitPayloadMissing = explicitPayloadMissing
            };
        }

        /// <summary>
        /// 无损读取既有 proxy.ini 文本：优先识别 BOM，其次严格 UTF-8，最后回退 Windows 当前 ANSI 代码页（CP_ACP），
        /// 避免覆盖非 UTF-8 历史配置文件时产生乱码损坏。
        /// </summary>
        private static bool TryDecodeExistingIni(byte[] rawBytes, out string decodedText)
        {
            decodedText = string.Empty;
            if (rawBytes == null || rawBytes.Length == 0)
            {
                return true;
            }

            // UTF-16 LE BOM
            if (rawBytes.Length >= 2 && rawBytes[0] == 0xFF && rawBytes[1] == 0xFE)
            {
                decodedText = Encoding.Unicode.GetString(rawBytes, 2, rawBytes.Length - 2);
                return true;
            }
            // UTF-16 BE BOM
            if (rawBytes.Length >= 2 && rawBytes[0] == 0xFE && rawBytes[1] == 0xFF)
            {
                decodedText = Encoding.BigEndianUnicode.GetString(rawBytes, 2, rawBytes.Length - 2);
                return true;
            }
            // UTF-8 BOM
            if (rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF)
            {
                try
                {
                    decodedText = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(rawBytes, 3, rawBytes.Length - 3);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            // 无 BOM：先尝试严格 UTF-8
            try
            {
                decodedText = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(rawBytes);
                return true;
            }
            catch (DecoderFallbackException)
            {
                // 回退 Windows 系统 ANSI 代码页 (CP_ACP = 0, MB_ERR_INVALID_CHARS = 8)
                int needed = MultiByteToWideChar(0u, 8u, rawBytes, rawBytes.Length, null, 0);
                if (needed <= 0)
                {
                    return false;
                }
                var chars = new char[needed];
                int written = MultiByteToWideChar(0u, 8u, rawBytes, rawBytes.Length, chars, needed);
                if (written <= 0)
                {
                    return false;
                }
                decodedText = new string(chars, 0, written);
                return true;
            }
        }

        private static void WriteFileAtomically(string targetPath, byte[] bytes)
        {
            var dir = Path.GetDirectoryName(targetPath);
            var tmpPath = Path.Combine(dir ?? ".", $".{Path.GetFileName(targetPath)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllBytes(tmpPath, bytes);
                File.Move(tmpPath, targetPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tmpPath))
                {
                    try { File.Delete(tmpPath); } catch { }
                }
            }
        }

        /// <summary>
        /// 合并更新 [UDP] 节中的 Mode / DecoyCount / PayloadFile，完整保留其它节、未识别的 [UDP] 键（如 DecoyTtl）及注释。
        /// </summary>
        private static string MergeUdpSection(string existingText, string mode, string decoyCount, string managedPayloadEntry, bool clearManagedPayload)
        {
            var lines = new List<string>();
            if (!string.IsNullOrEmpty(existingText))
            {
                using var reader = new StringReader(existingText);
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    lines.Add(line);
                }
            }

            int udpHeaderIndex = -1;
            int udpEndIndex = lines.Count;
            for (int i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    var secName = trimmed.Substring(1, trimmed.Length - 2).Trim();
                    if (udpHeaderIndex < 0)
                    {
                        if (string.Equals(secName, "UDP", StringComparison.OrdinalIgnoreCase))
                        {
                            udpHeaderIndex = i;
                        }
                    }
                    else
                    {
                        udpEndIndex = i;
                        break;
                    }
                }
            }

            if (udpHeaderIndex < 0)
            {
                // 追加新的 [UDP] 节
                while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[lines.Count - 1]))
                {
                    lines.RemoveAt(lines.Count - 1);
                }
                if (lines.Count > 0)
                {
                    lines.Add(string.Empty);
                }
                lines.Add("[UDP]");
                lines.Add($"Mode={mode}");
                lines.Add($"DecoyCount={decoyCount}");
                if (!string.IsNullOrEmpty(managedPayloadEntry))
                {
                    lines.Add($"PayloadFile={managedPayloadEntry}");
                }
            }
            else
            {
                var updatedUdpBody = new List<string>();
                bool wroteMode = false;
                bool wroteDecoy = false;
                bool wrotePayload = false;

                for (int i = udpHeaderIndex + 1; i < udpEndIndex; i++)
                {
                    var rawLine = lines[i];
                    var trimmed = rawLine.Trim();
                    if (trimmed.StartsWith("#") || trimmed.StartsWith(";") || !trimmed.Contains('='))
                    {
                        updatedUdpBody.Add(rawLine);
                        continue;
                    }

                    int eq = trimmed.IndexOf('=');
                    var key = trimmed.Substring(0, eq).Trim();
                    var val = trimmed.Substring(eq + 1).Trim();

                    if (string.Equals(key, "Mode", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!wroteMode)
                        {
                            updatedUdpBody.Add($"Mode={mode}");
                            wroteMode = true;
                        }
                    }
                    else if (string.Equals(key, "DecoyCount", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!wroteDecoy)
                        {
                            updatedUdpBody.Add($"DecoyCount={decoyCount}");
                            wroteDecoy = true;
                        }
                    }
                    else if (string.Equals(key, "PayloadFile", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrEmpty(managedPayloadEntry))
                        {
                            if (!wrotePayload)
                            {
                                updatedUdpBody.Add($"PayloadFile={managedPayloadEntry}");
                                wrotePayload = true;
                            }
                        }
                        else if (clearManagedPayload ||
                                 string.Equals(StripBalancedQuotes(val), ManagedUdpPayloadFileName, StringComparison.OrdinalIgnoreCase))
                        {
                            // 仅移除托管前导条目（或在显式配置失效时清理），保留用户其他无关键
                        }
                        else
                        {
                            updatedUdpBody.Add(rawLine);
                        }
                    }
                    else
                    {
                        // 保留未识别的用户键（例如 DecoyTtl 或自定义字段）
                        updatedUdpBody.Add(rawLine);
                    }
                }

                // 将尚未写入的托管键插入到该节尾部空行之前
                int insertPos = updatedUdpBody.Count;
                while (insertPos > 0 && string.IsNullOrWhiteSpace(updatedUdpBody[insertPos - 1]))
                {
                    insertPos--;
                }
                var toInsert = new List<string>();
                if (!wroteMode) toInsert.Add($"Mode={mode}");
                if (!wroteDecoy) toInsert.Add($"DecoyCount={decoyCount}");
                if (!string.IsNullOrEmpty(managedPayloadEntry) && !wrotePayload)
                {
                    toInsert.Add($"PayloadFile={managedPayloadEntry}");
                }
                updatedUdpBody.InsertRange(insertPos, toInsert);

                lines.RemoveRange(udpHeaderIndex + 1, udpEndIndex - (udpHeaderIndex + 1));
                lines.InsertRange(udpHeaderIndex + 1, updatedUdpBody);
            }

            return string.Join("\r\n", lines) + "\r\n";
        }

        /// <summary>
        /// 将启动器 Config.ini 的 [UDP] 配置（及可选前导包）安全、原子地同步至 app-* 目录。
        /// 顺序：1) 原子发布新前导包 -> 2) 原子发布 UTF-16 LE proxy.ini -> 3) 清理已弃用的托管前导包。
        /// </summary>
        private static bool SyncUdpConfigToAppDir(string appDir, UdpSyncSnapshot snapshot)
        {
            if (snapshot == null || !snapshot.HasConfigFile)
            {
                return true;
            }

            try
            {
                var managedPayloadDst = Path.Combine(appDir, ManagedUdpPayloadFileName);
                string managedPayloadEntry = null;

                // 1. 先原子发布前导包（仅当实际字节内容变化时写入）
                if (snapshot.ManagedPayloadBytes != null && snapshot.ManagedPayloadBytes.Length > 0)
                {
                    bool needWritePayload = true;
                    if (File.Exists(managedPayloadDst))
                    {
                        try
                        {
                            var existingPayload = File.ReadAllBytes(managedPayloadDst);
                            if (existingPayload.Length == snapshot.ManagedPayloadBytes.Length &&
                                existingPayload.SequenceEqual(snapshot.ManagedPayloadBytes))
                            {
                                needWritePayload = false;
                            }
                        }
                        catch
                        {
                            needWritePayload = true;
                        }
                    }

                    if (needWritePayload)
                    {
                        WriteFileAtomically(managedPayloadDst, snapshot.ManagedPayloadBytes);
                    }
                    managedPayloadEntry = ManagedUdpPayloadFileName;
                }

                // 2. 读取并无损合并现有 proxy.ini，随后原子发布为 UTF-16 LE
                var targetProxyIni = Path.Combine(appDir, "proxy.ini");
                byte[] existingIniBytes = null;
                string existingIniText = string.Empty;

                if (File.Exists(targetProxyIni))
                {
                    existingIniBytes = File.ReadAllBytes(targetProxyIni);
                    if (!TryDecodeExistingIni(existingIniBytes, out existingIniText))
                    {
                        SimpleLogger.Instance.Info($"[UDP] 无法安全识别现有 {targetProxyIni} 的文本编码，为防止损坏已跳过覆写");
                        return false;
                    }
                }

                var mergedText = MergeUdpSection(
                    existingIniText,
                    snapshot.Mode,
                    snapshot.DecoyCount,
                    managedPayloadEntry,
                    snapshot.ExplicitPayloadMissing);

                var desiredBytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(mergedText)).ToArray();
                bool needWriteIni = existingIniBytes == null ||
                                    existingIniBytes.Length != desiredBytes.Length ||
                                    !existingIniBytes.SequenceEqual(desiredBytes);

                if (needWriteIni)
                {
                    WriteFileAtomically(targetProxyIni, desiredBytes);
                }

                // 3. 仅在 proxy.ini 原子发布成功后，才清理不再引用的旧托管前导包
                if (string.IsNullOrEmpty(managedPayloadEntry) && File.Exists(managedPayloadDst))
                {
                    try { File.Delete(managedPayloadDst); } catch { }
                }

                return true;
            }
            catch (Exception ex)
            {
                SimpleLogger.Instance.Error(ex);
                return false;
            }
        }

        private static void ShowError(string title, string message)
        {
            SimpleLogger.Instance.Info($"[ShowError]{title}-{message}");
            MsgBox.Show(title, message, MsgBoxButtons.OK);
        }
    }
}
