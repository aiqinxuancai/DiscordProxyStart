using DiscordProxyStart.Services;
using DiscordProxyStart.Utils;
using Microsoft.VisualBasic;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace DiscordProxyStart.Servers
{
    internal class WinStartManager
    {

        public static void Start()
        {

            var iniPath = Path.Combine(AppContext.BaseDirectory, "Config.ini");
            IniFile ini = new IniFile(iniPath);

            //如果配置文件中有配置
            var setupPath = SetupPathHelper.GetInstallPath("Discord");
            if (File.Exists(iniPath))
            {
                var customPath = ini.GetValue("Config", "Path");
                if (!string.IsNullOrWhiteSpace(customPath))
                {
                    setupPath = customPath;
                }
            }

            if (string.IsNullOrEmpty(setupPath))
            {
                ShowError(LocalizationManager.Instance.GetString("Error"), LocalizationManager.Instance.GetString("DiscordNotFound1"));
                return;
            }

            if (!Directory.Exists(setupPath))
            {
                //安装目录不存在，使用另外的方式检查Discord.exe
                var exePath = SetupPathHelper.GetDiscordExePath("Discord");
                
                if (File.Exists(exePath))
                {
                    PortableStart(exePath);
                }
                else
                {
                    ShowError(LocalizationManager.Instance.GetString("Error"), LocalizationManager.Instance.GetString("DiscordNotFound2"));
                    return;
                }
                
            }
            else
            {
                //正常安装由此启动
                NormalStart(setupPath);
            }

        }

        
        /// <summary>
        /// 绿色版启动
        /// </summary>
        /// <param name="exePath"></param>
        private static void PortableStart(string exePath)
        {
            try
            {
                var setupPath = Path.GetDirectoryName(Path.GetDirectoryName(exePath));
                SimpleLogger.Instance.Info("正在准备启动...");
                var appPath = GetAppPath(setupPath);
                var proxy = GetProxy();

                var copyResult = CopyVersionDll(setupPath);

                //TODO 自动gost转换socks代理？

                var appPathFirst = appPath.lastVersionPath;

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

                    //TODO 等待升级窗口出现并销毁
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
                var copyResult = CopyVersionDll(setupPath);

                //TODO 自动gost转换socks代理？

                var appPath = appPaths.lastVersionPath; //TODO 需要取最新版本 并且循环
                if (!string.IsNullOrEmpty(proxy) && copyResult && Directory.Exists(appPath))
                {
                    SimpleLogger.Instance.Info($"启动进程 {updatePath} ...");
                    var process = new Process();
                    process.StartInfo.FileName = updatePath;
                    process.StartInfo.Arguments = $"--processStart {GetPathDiscordName(appPath)} --a=--proxy-server={proxy}";
                    process.StartInfo.WorkingDirectory = appPath;
                    ApplyProxyEnvironment(process.StartInfo, proxy);
                    process.Start();

                    //TODO 等待升级窗口出现并销毁
                    WaitUpdater(setupPath);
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
            //等待窗口出现
            while (User32.FindWindow("Chrome_WidgetWin_1", "Discord Updater") == 0)
            {
                Task.Delay(100).Wait();
                fullWaitCount += 100;
                if (fullWaitCount > 30 * 1000) //30秒没发现进程有启动
                {
                    //没有正确启动 返回
                    return;
                }
            }

            SimpleLogger.Instance.Info("[Discord Updater]已创建，准备释放DLL文件");

            while (User32.FindWindow("Chrome_WidgetWin_1", "Discord Updater") > 0) //等待更新窗口销毁
            {
                CopyVersionDll(setupPath);
                Task.Delay(100).Wait();
            }

            SimpleLogger.Instance.Info("[Discord Updater]已销毁");
        }


        private static string GetProxy()
        {
            //读取本地ini配置，读取
            var iniPath = Path.Combine(AppContext.BaseDirectory, "Config.ini");

            IniFile ini = new IniFile(iniPath);


            if (!File.Exists(iniPath))
            {
                var firstIni = """
                    [Config]
                    Proxy=
                    """;
                File.WriteAllText(iniPath, firstIni);

                //创建文件
                throw new Exception(LocalizationManager.Instance.GetString("ConfigNotFound"));
            }

            var proxy = ini.GetValue("Config", "Proxy").Replace("\"", "").Trim();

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
            
            //如果是需要认证的，则采用gost转发的策略
            if (proxyParser.RequiresAuthentication)
            {
                try
                {
                    var port = GostManager.Instance.StartProxy(proxy);
                    return $"http://127.0.0.1:{port}";
                }
                catch (Exception ex)
                {
                }
    
            }

           
            return proxy;
        }

        /// <summary>
        /// 为子进程注入代理环境变量以兼容 Discord 1.0.9273+ 的 Rust 更新器（updater.node）。
        ///
        /// 1.0.9273 起 updater_client::proxy 禁用了 reqwest 默认的 auto_sys_proxy，
        /// 改为自行读取环境变量 HTTP_PROXY / ALL_PROXY / NO_PROXY 与注册表系统代理，
        /// 且不再读取 HTTPS_PROXY，导致旧版仅 hook HTTP_PROXY/HTTPS_PROXY 的方案失效。
        /// 注入 ALL_PROXY 可使更新器的 HTTPS 请求走指定代理（当 Windows 系统代理开启时，
        /// 注册表 ProxyServer 对应的 Proxy::https 优先级高于 ALL_PROXY）。
        /// </summary>
        private static void ApplyProxyEnvironment(ProcessStartInfo startInfo, string proxy)
        {
            if (string.IsNullOrWhiteSpace(proxy))
            {
                return;
            }

            var value = proxy.Replace("\"", "").Trim();
            if (value.Length == 0)
            {
                return;
            }

            // 自定义 Environment 要求 UseShellExecute 为 false
            startInfo.UseShellExecute = false;

            // updater_client::proxy 检测到 REQUEST_METHOD（CGI 环境）时会禁用所有代理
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
            Version lastVersion = new Version(0,0,0,0);
            string lastPath = "";


            foreach (var subDir in subDirs)
            {
                var dirName = Path.GetFileName(subDir);
                Console.WriteLine(dirName);
                if (dirName.StartsWith("app-")) //理论上有一个，遇到升级可能有两个，特殊情况可能存在空文件夹
                {
                    var verStr = dirName.Replace("app-", "");
                    if (Version.TryParse(verStr, out var version))
                    {
                        if (version > lastVersion)
                        {
                            lastVersion = version;
                            lastPath = subDir;
                        }
                        paths.Add(subDir);
                    }
                }
            }

            return (paths, lastPath);
        }


        private static string GetPathDiscordName(string path)
        {
            var mainExeFileName = string.Empty;
            if (File.Exists(Path.Combine(path, "Discord.exe")))
            {
                mainExeFileName = "Discord.exe";
            }
            else if (File.Exists(Path.Combine(path, "DiscordCanary.exe")))
            {
                mainExeFileName = "DiscordCanary.exe";
            }
            return mainExeFileName;
        }

        /// <summary>
        /// 获取Discord目录的下所有app-开头目录并检查是否有version.dll,如果没有则复制
        /// </summary>
        /// <param name="setupPath"></param>
        /// <returns></returns>
        private static bool CopyVersionDll(string setupPath)
        {
            var appPath = GetAppPath(setupPath);

            //TODO 自动下载缺少的dll？
            var runCount = 0;
            foreach (var path in appPath.allPaths)
            {

                try
                {
                    var discordExeName = GetPathDiscordName(path);
                    if (!string.IsNullOrEmpty(discordExeName))
                    {
                        var discordExePath = Path.Combine(path, discordExeName);
                        var exeMachineType = PEUtils.GetExecutableMachineType(discordExePath);
                        var targetDllPath = Path.Combine(path, "version.dll");
                        var dllFilePath = Path.Combine(AppContext.BaseDirectory, "x86", "version.dll");

                       


                        if (exeMachineType == PEUtils.MachineType.IMAGE_FILE_MACHINE_AMD64)
                        {
                            dllFilePath = Path.Combine(AppContext.BaseDirectory, "x64", "version.dll");
                        }

                        SimpleLogger.Instance.Info($"[CopyVersionDll]正在复制DLL文件 {dllFilePath} -> ...");


                        if (!File.Exists(dllFilePath))
                        {
                            throw new FileNotFoundException(LocalizationManager.Instance.GetString("DllNotFound", dllFilePath));
                        }
                        if (!File.Exists(discordExePath))
                        {
                            throw new FileNotFoundException(LocalizationManager.Instance.GetString("DiscordExeNotFound", discordExePath));
                        }

                        if (!File.Exists(targetDllPath))
                        {
                            File.Copy(dllFilePath, targetDllPath, true); //TODO 文件有可能被占用?
                        }
                        else
                        {
                            //用于处理已经存在旧版本的情况
                            var nowDllInfo = new FileInfo(targetDllPath);
                            var dllInfo = new FileInfo(dllFilePath);
                            if (dllInfo.Length != nowDllInfo.Length)
                            {
                                File.Copy(dllFilePath, targetDllPath, true); //TODO 文件有可能被占用?
                            }
                        }
                        runCount++;
                    }
                }
                catch (Exception ex)
                {
                    //某个目录无法复制，可能是原因目录是空的，或者没有权限等问题。
                    SimpleLogger.Instance.Error(ex);
                }
            }


            return runCount > 0;

        }

        private static void ShowError(string title, string message)
        {
            SimpleLogger.Instance.Info(@"[ShowError]{title}-{message}");
            MsgBox.Show(title, message, MsgBoxButtons.OK);
           
        }
    }
}
