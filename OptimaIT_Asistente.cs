using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace OptimaIT
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public class MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
        public MEMORYSTATUSEX() { this.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)); }
    }

    public static class HardwareInfoCollector
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        public static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ").Trim();
        }

        public static string GetSerialNumber()
        {
            try
            {
                object sn = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemSerialNumber", null);
                if (sn != null)
                {
                    string str = sn.ToString().Trim();
                    if (str.Length > 2 && str.IndexOf("Default", StringComparison.OrdinalIgnoreCase) < 0 && str.IndexOf("To be filled", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        return str;
                    }
                }
                object bsn = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "BaseBoardSerialNumber", null);
                if (bsn != null)
                {
                    string str = bsn.ToString().Trim();
                    if (str.Length > 2 && str.IndexOf("Default", StringComparison.OrdinalIgnoreCase) < 0 && str.IndexOf("To be filled", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        return str;
                    }
                }
            }
            catch { }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -Command \"(Get-CimInstance Win32_BIOS).SerialNumber\"";
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    string outStr = p.StandardOutput.ReadToEnd().Trim();
                    if (p.WaitForExit(3000) && !string.IsNullOrEmpty(outStr))
                    {
                        return outStr;
                    }
                }
            }
            catch { }

            return "No disponible";
        }

        public static string GetLocalIp()
        {
            try
            {
                using (System.Net.Sockets.Socket socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, 0))
                {
                    socket.Connect("8.8.8.8", 65530);
                    System.Net.IPEndPoint endPoint = socket.LocalEndPoint as System.Net.IPEndPoint;
                    if (endPoint != null)
                    {
                        return endPoint.Address.ToString();
                    }
                }
            }
            catch { }
            try
            {
                foreach (IPAddress ip in Dns.GetHostAddresses(Dns.GetHostName()))
                {
                    if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    {
                        return ip.ToString();
                    }
                }
            }
            catch { }
            return "127.0.0.1";
        }

        public static string CollectAllSpecsJson()
        {
            string hostname = Environment.MachineName;
            string username = Environment.UserName;
            string userDomain = Environment.UserDomainName;
            string localIp = GetLocalIp();

            string os = "";
            string prodId = "";
            string machineGuid = "";
            string cpu = "";
            string mfg = "";
            string model = "";

            try
            {
                // Access 64-bit Registry directly to prevent 32-bit Wow6432Node redirection
                RegistryView regView = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, regView))
                {
                    // 1. Exact Windows OS Name & Build
                    using (RegistryKey winKey = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    {
                        if (winKey != null)
                        {
                            object oProd = winKey.GetValue("ProductName");
                            object oVer = winKey.GetValue("DisplayVersion");
                            object oBuild = winKey.GetValue("CurrentBuild");
                            object oPid = winKey.GetValue("ProductId");

                            string osName = oProd != null ? oProd.ToString().Trim() : "Windows";
                            string buildStr = oBuild != null ? oBuild.ToString().Trim() : "";
                            int buildNum = 0;
                            int.TryParse(buildStr, out buildNum);

                            // Windows 11 compatibility fix: Microsoft keeps "Windows 10" in ProductName when build >= 22000
                            if (buildNum >= 22000 && osName.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
                            {
                                osName = "Windows 11" + osName.Substring("Windows 10".Length);
                            }

                            string verStr = oVer != null ? oVer.ToString().Trim() : "";
                            if (!string.IsNullOrEmpty(verStr))
                            {
                                os = osName + " (" + verStr + ")";
                            }
                            else
                            {
                                os = osName;
                            }
                            os += Environment.Is64BitOperatingSystem ? " 64-bit" : " 32-bit";

                            if (oPid != null && !string.IsNullOrEmpty(oPid.ToString().Trim()))
                            {
                                prodId = oPid.ToString().Trim();
                            }
                        }
                    }

                    // 2. Machine GUID
                    using (RegistryKey cryptoKey = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                    {
                        if (cryptoKey != null)
                        {
                            object oGuid = cryptoKey.GetValue("MachineGuid");
                            if (oGuid != null) machineGuid = oGuid.ToString().Trim();
                        }
                    }

                    // 3. CPU Processor Model
                    using (RegistryKey cpuKey = baseKey.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                    {
                        if (cpuKey != null)
                        {
                            object oCpu = cpuKey.GetValue("ProcessorNameString");
                            if (oCpu != null) cpu = oCpu.ToString().Trim();
                        }
                    }

                    // 4. System Manufacturer & Model
                    using (RegistryKey biosKey = baseKey.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
                    {
                        if (biosKey != null)
                        {
                            object oMfg = biosKey.GetValue("SystemManufacturer");
                            object oModel = biosKey.GetValue("SystemProductName");
                            if (oMfg != null) mfg = oMfg.ToString().Trim();
                            if (oModel != null) model = oModel.ToString().Trim();

                            if (string.IsNullOrEmpty(mfg) || mfg.IndexOf("System manufacturer", StringComparison.OrdinalIgnoreCase) >= 0 || mfg.IndexOf("Default", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                object bMfg = biosKey.GetValue("BaseBoardManufacturer");
                                if (bMfg != null && !string.IsNullOrEmpty(bMfg.ToString().Trim())) mfg = bMfg.ToString().Trim();
                            }
                            if (string.IsNullOrEmpty(model) || model.IndexOf("System Product Name", StringComparison.OrdinalIgnoreCase) >= 0 || model.IndexOf("Default", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                object bModel = biosKey.GetValue("BaseBoardProduct");
                                if (bModel != null && !string.IsNullOrEmpty(bModel.ToString().Trim())) model = bModel.ToString().Trim();
                            }
                        }
                    }
                }
            }
            catch { }

            // Secondary CIM fallback if Manufacturer or Model is still generic
            if (string.IsNullOrEmpty(mfg) || mfg.IndexOf("System manufacturer", StringComparison.OrdinalIgnoreCase) >= 0 || mfg.IndexOf("Default", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"(Get-CimInstance Win32_ComputerSystem).Manufacturer\"");
                    psi.UseShellExecute = false;
                    psi.RedirectStandardOutput = true;
                    psi.CreateNoWindow = true;
                    using (Process p = Process.Start(psi))
                    {
                        string outStr = p.StandardOutput.ReadToEnd().Trim();
                        if (p.WaitForExit(3000) && !string.IsNullOrEmpty(outStr)) mfg = outStr;
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(model) || model.IndexOf("System Product Name", StringComparison.OrdinalIgnoreCase) >= 0 || model.IndexOf("Default", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"(Get-CimInstance Win32_ComputerSystem).Model\"");
                    psi.UseShellExecute = false;
                    psi.RedirectStandardOutput = true;
                    psi.CreateNoWindow = true;
                    using (Process p = Process.Start(psi))
                    {
                        string outStr = p.StandardOutput.ReadToEnd().Trim();
                        if (p.WaitForExit(3000) && !string.IsNullOrEmpty(outStr)) model = outStr;
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(cpu)) cpu = "Procesador x86/x64";
            if (string.IsNullOrEmpty(mfg)) mfg = "Equipo Windows";
            if (string.IsNullOrEmpty(model)) model = "PC / Portátil";
            if (string.IsNullOrEmpty(os)) os = Environment.OSVersion.ToString();

            string serialNumber = GetSerialNumber();

            double totalRamGb = 0;
            double freeRamGb = 0;
            double usedRamGb = 0;
            int ramPct = 0;
            try
            {
                MEMORYSTATUSEX memStatus = new MEMORYSTATUSEX();
                if (GlobalMemoryStatusEx(memStatus))
                {
                    totalRamGb = Math.Round((double)memStatus.ullTotalPhys / (1024 * 1024 * 1024), 1);
                    freeRamGb = Math.Round((double)memStatus.ullAvailPhys / (1024 * 1024 * 1024), 1);
                    usedRamGb = Math.Round(totalRamGb - freeRamGb, 1);
                    ramPct = (int)memStatus.dwMemoryLoad;
                }
            }
            catch { }

            StringBuilder sbDisks = new StringBuilder();
            sbDisks.Append("[");
            bool firstDisk = true;
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (d.IsReady && d.DriveType == DriveType.Fixed)
                    {
                        if (!firstDisk) sbDisks.Append(",");
                        firstDisk = false;
                        double dTotal = Math.Round((double)d.TotalSize / (1024 * 1024 * 1024), 1);
                        double dFree = Math.Round((double)d.TotalFreeSpace / (1024 * 1024 * 1024), 1);
                        double dUsed = Math.Round(dTotal - dFree, 1);
                        int dPct = (dTotal > 0) ? (int)Math.Round((dUsed / dTotal) * 100) : 0;
                        string label = !string.IsNullOrEmpty(d.VolumeLabel) ? d.VolumeLabel : "Disco Local";

                        sbDisks.Append("{");
                        sbDisks.Append("\"name\":\"" + EscapeJson(d.Name) + "\",");
                        sbDisks.Append("\"label\":\"" + EscapeJson(label) + "\",");
                        sbDisks.Append("\"total_gb\":" + dTotal.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",");
                        sbDisks.Append("\"used_gb\":" + dUsed.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",");
                        sbDisks.Append("\"free_gb\":" + dFree.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",");
                        sbDisks.Append("\"used_pct\":" + dPct);
                        sbDisks.Append("}");
                    }
                }
            }
            catch { }
            sbDisks.Append("]");

            StringBuilder sb = new StringBuilder();
            sb.Append("{");
            sb.Append("\"hostname\":\"" + EscapeJson(hostname) + "\",");
            sb.Append("\"username\":\"" + EscapeJson(username) + "\",");
            sb.Append("\"user_domain\":\"" + EscapeJson(userDomain) + "\",");
            sb.Append("\"local_ip\":\"" + EscapeJson(localIp) + "\",");
            sb.Append("\"os\":\"" + EscapeJson(os) + "\",");
            sb.Append("\"product_id\":\"" + EscapeJson(prodId) + "\",");
            sb.Append("\"machine_guid\":\"" + EscapeJson(machineGuid) + "\",");
            sb.Append("\"serial_number\":\"" + EscapeJson(serialNumber) + "\",");
            sb.Append("\"manufacturer\":\"" + EscapeJson(mfg) + "\",");
            sb.Append("\"model\":\"" + EscapeJson(model) + "\",");
            sb.Append("\"processor\":\"" + EscapeJson(cpu) + "\",");
            sb.Append("\"cpu_cores\":" + Environment.ProcessorCount + ",");
            sb.Append("\"recorded_at\":\"" + DateTime.Now.ToString("dd/MM/yyyy HH:mm") + "\",");
            sb.Append("\"ram\":{");
            sb.Append("\"total_gb\":" + totalRamGb.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",");
            sb.Append("\"used_gb\":" + usedRamGb.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",");
            sb.Append("\"free_gb\":" + freeRamGb.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",");
            sb.Append("\"used_pct\":" + ramPct);
            sb.Append("},");
            sb.Append("\"disks\":" + sbDisks.ToString());
            sb.Append("}");

            return sb.ToString();
        }

        public static string CollectLiveMetricsJson()
        {
            return "{}";
        }
    }

    public class AssistantForm : Form
    {
        private string sessionId = "";
        private string rustdeskId = "";
        private string clientType = "personal"; // "personal" o "empresa"
        private string serverUrl = "https://optimait.155.133.197.176.sslip.io";
        private string serverIp = "155.133.197.176";
        private string serverKey = "wB87lzDNRVD2atA73W41bVP0VmYuzl0oiWU2QitF0hU=";
        private System.Windows.Forms.Timer timer;
        private Label lblStatus;
        private Label lblId;
        private Label lblDesc;
        private Label lblBadgeType;
        private Button btnDisconnect;

        public static string QueryServiceState(string serviceName)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("sc.exe", "query " + serviceName);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        string output = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(3000);
                        if (output.IndexOf("RUNNING", StringComparison.OrdinalIgnoreCase) >= 0) return "RUNNING";
                        if (output.IndexOf("STOPPED", StringComparison.OrdinalIgnoreCase) >= 0) return "STOPPED";
                        if (output.IndexOf("STOP_PENDING", StringComparison.OrdinalIgnoreCase) >= 0) return "STOP_PENDING";
                        if (output.IndexOf("START_PENDING", StringComparison.OrdinalIgnoreCase) >= 0) return "START_PENDING";
                    }
                }
            }
            catch { }
            return "NONE";
        }

        public static void StopServiceSync(string serviceName)
        {
            try
            {
                using (Process pSc = Process.Start(new ProcessStartInfo("sc.exe", "stop " + serviceName) { UseShellExecute = false, CreateNoWindow = true }))
                {
                    if (pSc != null) pSc.WaitForExit(3000);
                }
            }
            catch { }

            for (int i = 0; i < 20; i++)
            {
                string st = QueryServiceState(serviceName);
                if (st == "STOPPED" || st == "NONE") break;
                Thread.Sleep(500);
            }

            try
            {
                using (Process pK = Process.Start(new ProcessStartInfo("taskkill.exe", "/F /IM OptimaIT.exe /T") { UseShellExecute = false, CreateNoWindow = true })) { if (pK != null) pK.WaitForExit(2000); }
                using (Process pK = Process.Start(new ProcessStartInfo("taskkill.exe", "/F /IM rustdesk.exe /T") { UseShellExecute = false, CreateNoWindow = true })) { if (pK != null) pK.WaitForExit(2000); }
            }
            catch { }
            Thread.Sleep(300);
        }

        public static bool StartServiceSync(string serviceName, string targetExe)
        {
            try
            {
                if (!string.IsNullOrEmpty(targetExe) && File.Exists(targetExe))
                {
                    using (Process pSc = Process.Start(new ProcessStartInfo("sc.exe", "config " + serviceName + " start= auto binpath= \"\\\"" + targetExe + "\\\" --service\" DisplayName= \"OptimaIT Service\"") { UseShellExecute = false, CreateNoWindow = true }))
                    {
                        if (pSc != null) pSc.WaitForExit(3000);
                    }
                }
                using (Process pSc = Process.Start(new ProcessStartInfo("sc.exe", "start " + serviceName) { UseShellExecute = false, CreateNoWindow = true }))
                {
                    if (pSc != null) pSc.WaitForExit(3000);
                }
            }
            catch { }

            for (int i = 0; i < 24; i++)
            {
                if (QueryServiceState(serviceName) == "RUNNING") return true;
                Thread.Sleep(500);
            }
            return false;
        }

        public static bool IsTomlBracketsBalanced(string content)
        {
            if (string.IsNullOrEmpty(content)) return true;
            int depth = 0;
            bool inSingle = false;
            bool inDouble = false;
            for (int i = 0; i < content.Length; i++)
            {
                char c = content[i];
                if (c == '\'' && !inDouble) inSingle = !inSingle;
                else if (c == '"' && !inSingle && (i == 0 || content[i - 1] != '\\')) inDouble = !inDouble;
                else if (!inSingle && !inDouble)
                {
                    if (c == '[') depth++;
                    else if (c == ']')
                    {
                        depth--;
                        if (depth < 0) return false;
                    }
                }
            }
            return depth == 0;
        }

        public static string BuildValidOptimaItToml(string existingToml, string password, string targetId)
        {
            bool balanced = IsTomlBracketsBalanced(existingToml);
            List<string> rootLines = new List<string>();
            List<string> sectionLines = new List<string>();

            string existingEncId = "";
            string existingId = "";
            string existingPwd = "";
            string existingSalt = "";

            if (!string.IsNullOrEmpty(existingToml))
            {
                string[] lines = existingToml.Replace("\r\n", "\n").Split('\n');
                bool inSection = false;
                bool skippingBrokenKeyPair = false;

                for (int i = 0; i < lines.Length; i++)
                {
                    string raw = lines[i];
                    string trim = raw.Trim();

                    if (trim.StartsWith("[") && trim.EndsWith("]") && !trim.StartsWith("[[") && trim.IndexOf('=') < 0)
                    {
                        skippingBrokenKeyPair = false;
                        inSection = true;
                        sectionLines.Add(raw);
                        continue;
                    }

                    if (inSection)
                    {
                        sectionLines.Add(raw);
                        continue;
                    }

                    if (skippingBrokenKeyPair)
                    {
                        if (trim.Contains("=") && !trim.StartsWith("["))
                        {
                            skippingBrokenKeyPair = false;
                        }
                        else
                        {
                            continue;
                        }
                    }

                    if (Regex.IsMatch(trim, @"^enc_id\s*="))
                    {
                        existingEncId = trim;
                        continue;
                    }
                    if (Regex.IsMatch(trim, @"^id\s*="))
                    {
                        existingId = trim;
                        continue;
                    }
                    if (Regex.IsMatch(trim, @"^password\s*="))
                    {
                        existingPwd = trim;
                        continue;
                    }
                    if (Regex.IsMatch(trim, @"^salt\s*="))
                    {
                        existingSalt = trim;
                        continue;
                    }
                    if (Regex.IsMatch(trim, @"^key_confirmed\s*="))
                    {
                        continue;
                    }
                    if (Regex.IsMatch(trim, @"^key_pair\s*="))
                    {
                        if (!balanced)
                        {
                            skippingBrokenKeyPair = true;
                            continue;
                        }
                    }

                    if (!string.IsNullOrEmpty(trim))
                    {
                        rootLines.Add(raw);
                    }
                }
            }

            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrEmpty(existingEncId))
            {
                sb.AppendLine(existingEncId);
            }
            else if (!string.IsNullOrEmpty(existingId))
            {
                sb.AppendLine(existingId);
            }
            else if (!string.IsNullOrEmpty(targetId))
            {
                sb.AppendLine("id = '" + targetId + "'");
            }

            if (!string.IsNullOrEmpty(password))
            {
                sb.AppendLine("password = '" + password + "'");
                sb.AppendLine("salt = ''");
            }
            else
            {
                if (!string.IsNullOrEmpty(existingPwd)) sb.AppendLine(existingPwd);
                if (!string.IsNullOrEmpty(existingSalt)) sb.AppendLine(existingSalt);
            }

            foreach (string rl in rootLines)
            {
                sb.AppendLine(rl);
            }
            sb.AppendLine("key_confirmed = true");

            if (sectionLines.Count > 0)
            {
                sb.AppendLine();
                foreach (string sl in sectionLines)
                {
                    sb.AppendLine(sl);
                }
            }

            return sb.ToString();
        }

        public static void ApplyPasswordAndOptionsViaCli(string targetCli, string serverIp, string serverKey, string password)
        {
            if (string.IsNullOrEmpty(targetCli) || !File.Exists(targetCli)) return;
            string cliDir = Path.GetDirectoryName(targetCli);

            if (!string.IsNullOrEmpty(password))
            {
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    try
                    {
                        ProcessStartInfo psiPwd = new ProcessStartInfo();
                        psiPwd.FileName = targetCli;
                        psiPwd.WorkingDirectory = cliDir;
                        psiPwd.Arguments = "--password \"" + password + "\"";
                        psiPwd.UseShellExecute = false;
                        psiPwd.RedirectStandardOutput = true;
                        psiPwd.CreateNoWindow = true;
                        using (Process pPwd = Process.Start(psiPwd))
                        {
                            if (pPwd != null)
                            {
                                string outP = pPwd.StandardOutput.ReadToEnd();
                                pPwd.WaitForExit(4000);
                                if (outP.IndexOf("Done", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    break;
                                }
                            }
                        }
                    }
                    catch { }
                    Thread.Sleep(1000);
                }
            }

            string[] secOpts = new string[] {
                "custom-rendezvous-server " + serverIp + ":21116",
                "rendezvous-servers " + serverIp + ":21116",
                "relay-server " + serverIp + ":21117",
                "key " + serverKey,
                "approve-mode password",
                "verification-method use-both-passwords",
                "allow-remote-config-modification Y"
            };
            foreach (string sOpt in secOpts)
            {
                try
                {
                    ProcessStartInfo psiSec = new ProcessStartInfo(targetCli, "--option " + sOpt);
                    psiSec.WorkingDirectory = cliDir;
                    psiSec.UseShellExecute = false;
                    psiSec.CreateNoWindow = true;
                    using (Process pSec = Process.Start(psiSec)) { if (pSec != null) pSec.WaitForExit(3000); }
                }
                catch { }
            }
        }

        public static string GetInstalledRustDeskId()
        {
            string[] directExes = new string[] {
                @"C:\Program Files\OptimaIT\OptimaIT.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OptimaIT\OptimaIT.exe")
            };
            foreach (string dExe in directExes)
            {
                if (File.Exists(dExe))
                {
                    try
                    {
                        ProcessStartInfo psiD = new ProcessStartInfo();
                        psiD.FileName = dExe;
                        psiD.WorkingDirectory = Path.GetDirectoryName(dExe);
                        psiD.Arguments = "--get-id";
                        psiD.UseShellExecute = false;
                        psiD.RedirectStandardOutput = true;
                        psiD.CreateNoWindow = true;
                        using (Process pD = Process.Start(psiD))
                        {
                            string outD = pD.StandardOutput.ReadToEnd();
                            pD.WaitForExit(5000);
                            string[] dLines = outD.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                            for (int j = dLines.Length - 1; j >= 0; j--)
                            {
                                string l = dLines[j].Trim();
                                long dVal;
                                if (long.TryParse(l, out dVal) && l.Length >= 6)
                                {
                                    return l;
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            // Fallback: Read ONLY local id from OptimaIT.toml (NEVER remote_id from OptimaIT_local.toml)
            string[] tomlFiles = new string[] {
                @"C:\Windows\ServiceProfiles\LocalService\AppData\Roaming\OptimaIT\config\OptimaIT.toml",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"OptimaIT\config\OptimaIT.toml"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"OptimaIT\config\OptimaIT.toml")
            };
            foreach (string tf in tomlFiles)
            {
                if (File.Exists(tf))
                {
                    try
                    {
                        string content = File.ReadAllText(tf);
                        Match m = Regex.Match(content, @"(?:^|\n)\s*id\s*=\s*['""]([0-9]{6,12})['""]");
                        if (m.Success)
                        {
                            return m.Groups[1].Value;
                        }
                    }
                    catch { }
                }
            }
            return "";
        }

        public static void ConfigureAllRustDeskProfiles(string serverIp, string serverKey, string password = "", string targetId = "", bool restartService = true)
        {
            if (string.IsNullOrEmpty(targetId))
            {
                targetId = GetInstalledRustDeskId();
            }

            string targetExe = @"C:\Program Files\OptimaIT\OptimaIT.exe";
            if (!File.Exists(targetExe)) targetExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OptimaIT\OptimaIT.exe");

            // Stop service FIRST so nothing overwrites OptimaIT.toml while we update it
            if (restartService)
            {
                StopServiceSync("OptimaIT");
            }

            // OptimaIT2.toml: Servidores de encuentro, relay, llaves y acceso 100% desatendido por contraseña
            string config2 = "rendezvous_server = '" + serverIp + ":21116'\n" +
                             "relay_server = '" + serverIp + ":21117'\n" +
                             "key = '" + serverKey + "'\n" +
                             "serial = 999999999\n\n" +
                             "[options]\n" +
                             "key = '" + serverKey + "'\n" +
                             "custom-rendezvous-server = '" + serverIp + ":21116'\n" +
                             "rendezvous-servers = '" + serverIp + ":21116'\n" +
                             "relay-server = '" + serverIp + ":21117'\n" +
                             "approve-mode = 'password'\n" +
                             "verification-method = 'use-both-passwords'\n" +
                             "allow-remote-config-modification = 'Y'\n\n" +
                             "[keys_confirmed]\n" +
                             "\"" + serverIp + ":21116\" = true\n" +
                             "\"" + serverIp + "\" = true\n";

            string[] allCfgDirs = new string[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"OptimaIT\config"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"OptimaIT\config"),
                @"C:\Windows\System32\config\systemprofile\AppData\Roaming\OptimaIT\config",
                @"C:\Windows\SysWOW64\config\systemprofile\AppData\Roaming\OptimaIT\config",
                @"C:\Windows\ServiceProfiles\LocalService\AppData\Roaming\OptimaIT\config",
                @"C:\Windows\ServiceProfiles\NetworkService\AppData\Roaming\OptimaIT\config"
            };

            foreach (string d in allCfgDirs)
            {
                try
                {
                    if (!Directory.Exists(d)) Directory.CreateDirectory(d);

                    // 1. Escribir OptimaIT2.toml (Servidor y Opciones desatendidas)
                    File.WriteAllText(Path.Combine(d, "OptimaIT2.toml"), config2);

                    // 2. Actualizar OptimaIT.toml sin corromper enc_id ni key_pair (y reparando si estaba dañado)
                    string toml1Path = Path.Combine(d, "OptimaIT.toml");
                    string existingToml = File.Exists(toml1Path) ? File.ReadAllText(toml1Path) : "";
                    string updatedToml = BuildValidOptimaItToml(existingToml, password, targetId);
                    File.WriteAllText(toml1Path, updatedToml);
                }
                catch { }
            }

            if (restartService && File.Exists(targetExe))
            {
                bool started = StartServiceSync("OptimaIT", targetExe);
                if (started)
                {
                    Thread.Sleep(2500);
                    ApplyPasswordAndOptionsViaCli(targetExe, serverIp, serverKey, password);
                }
            }

            if (!string.IsNullOrEmpty(password))
            {
                try
                {
                    string stateDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OptimaIT");
                    if (!Directory.Exists(stateDir)) Directory.CreateDirectory(stateDir);
                    File.WriteAllText(Path.Combine(stateDir, "last_pwd.txt"), password);
                }
                catch { }
            }
        }

        public AssistantForm(string sId, string cType, string sHost = "", string sKey = "")
        {
            this.sessionId = sId;
            this.clientType = cType;
            if (!string.IsNullOrEmpty(sHost))
            {
                this.serverIp = sHost;
                if (!sHost.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !sHost.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    this.serverUrl = "https://" + sHost;
                }
                else
                {
                    this.serverUrl = sHost;
                }
            }
            if (!string.IsNullOrEmpty(sKey))
            {
                this.serverKey = sKey;
            }
            InitUI();
            this.Load += AssistantForm_Load;
            this.FormClosing += AssistantForm_FormClosing;
        }

        public static bool IsAdministrator()
        {
            try
            {
                WindowsIdentity identity = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        public static bool RelaunchAsAdmin(string[] args)
        {
            try
            {
                ProcessStartInfo proc = new ProcessStartInfo();
                proc.UseShellExecute = true;
                proc.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;
                proc.FileName = Application.ExecutablePath;
                string newArgs = "--elevated";
                if (args != null && args.Length > 0)
                {
                    newArgs += " " + string.Join(" ", args);
                }
                proc.Arguments = newArgs;
                proc.Verb = "runas"; // Requests Windows UAC elevation
                Process p = Process.Start(proc);
                if (p != null)
                {
                    Environment.Exit(0);
                    return true;
                }
            }
            catch
            {
                // User rejected UAC prompt or elevation is unavailable; return false to allow non-admin fallback!
            }
            return false;
        }

        private void InitUI()
        {
            this.Text = "OptimaIT - Soporte Técnico Remoto";
            this.Size = new Size(420, 390);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.ShowInTaskbar = true;
            this.BackColor = Color.FromArgb(248, 249, 250);

            try
            {
                string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"res\icon.ico");
                if (File.Exists(iconPath))
                {
                    this.Icon = new Icon(iconPath);
                }
            }
            catch { }

            // Header Banner
            Panel pnlHeader = new Panel();
            pnlHeader.Dock = DockStyle.Top;
            pnlHeader.Height = 85;
            pnlHeader.BackColor = Color.FromArgb(56, 116, 204); // OptimaIT Blue

            Label lblTitle = new Label();
            lblTitle.Text = "OptimaIT Soporte Remoto";
            lblTitle.Font = new Font("Segoe UI", 15, FontStyle.Bold);
            lblTitle.ForeColor = Color.White;
            lblTitle.Location = new Point(20, 16);
            lblTitle.AutoSize = true;
            pnlHeader.Controls.Add(lblTitle);

            Label lblSub = new Label();
            lblSub.Text = "Sesión: " + (string.IsNullOrEmpty(sessionId) ? "Directa" : sessionId);
            lblSub.Font = new Font("Segoe UI", 10, FontStyle.Regular);
            lblSub.ForeColor = Color.FromArgb(230, 240, 255);
            lblSub.Location = new Point(22, 48);
            lblSub.AutoSize = true;
            pnlHeader.Controls.Add(lblSub);

            lblBadgeType = new Label();
            lblBadgeType.Text = clientType == "empresa" ? "🏢 PERFIL EMPRESARIAL" : "👤 ASISTENCIA RÁPIDA";
            lblBadgeType.Font = new Font("Segoe UI", 8, FontStyle.Bold);
            lblBadgeType.ForeColor = Color.White;
            lblBadgeType.BackColor = clientType == "empresa" ? Color.FromArgb(231, 114, 34) : Color.FromArgb(40, 80, 140);
            lblBadgeType.Padding = new Padding(6, 3, 6, 3);
            lblBadgeType.Location = new Point(230, 48);
            lblBadgeType.AutoSize = true;
            pnlHeader.Controls.Add(lblBadgeType);

            this.Controls.Add(pnlHeader);

            // Body
            lblStatus = new Label();
            lblStatus.Text = "Iniciando servicio de asistencia...";
            lblStatus.Font = new Font("Segoe UI", 11, FontStyle.Bold);
            lblStatus.ForeColor = Color.FromArgb(40, 50, 70);
            lblStatus.Location = new Point(25, 110);
            lblStatus.Size = new Size(360, 30);
            lblStatus.TextAlign = ContentAlignment.MiddleCenter;
            this.Controls.Add(lblStatus);

            lblId = new Label();
            lblId.Text = "Obteniendo ID...";
            lblId.Font = new Font("Consolas", 14, FontStyle.Bold);
            lblId.ForeColor = Color.FromArgb(231, 114, 34); // OptimaIT Orange
            lblId.Location = new Point(25, 145);
            lblId.Size = new Size(360, 35);
            lblId.TextAlign = ContentAlignment.MiddleCenter;
            this.Controls.Add(lblId);

            lblDesc = new Label();
            if (clientType == "empresa")
            {
                lblDesc.Text = "Equipo configurado para soporte desatendido con permisos de administrador.\nIniciará automáticamente con el sistema.";
            }
            else
            {
                lblDesc.Text = "El técnico se conectará a su equipo a través de la red local.\nNo cierre esta ventana mientras recibe soporte.";
            }
            lblDesc.Font = new Font("Segoe UI", 9, FontStyle.Regular);
            lblDesc.ForeColor = Color.FromArgb(100, 110, 125);
            lblDesc.Location = new Point(25, 190);
            lblDesc.Size = new Size(360, 50);
            lblDesc.TextAlign = ContentAlignment.MiddleCenter;
            this.Controls.Add(lblDesc);

            // Disconnect button
            btnDisconnect = new Button();
            btnDisconnect.Text = "Finalizar Soporte";
            btnDisconnect.Font = new Font("Segoe UI", 10, FontStyle.Bold);
            btnDisconnect.BackColor = Color.FromArgb(239, 68, 68);
            btnDisconnect.ForeColor = Color.White;
            btnDisconnect.FlatStyle = FlatStyle.Flat;
            btnDisconnect.FlatAppearance.BorderSize = 0;
            btnDisconnect.Size = new Size(180, 40);
            btnDisconnect.Location = new Point(115, 270);
            btnDisconnect.Cursor = Cursors.Hand;
            btnDisconnect.Click += (s, e) => { this.Close(); };
            this.Controls.Add(btnDisconnect);
        }

        private void AssistantForm_Load(object sender, EventArgs e)
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;
                ServicePointManager.ServerCertificateValidationCallback = delegate { return true; };
            }
            catch { }
            Thread t = new Thread(BackgroundConnect);
            t.IsBackground = true;
            t.Start();
        }

        private void BackgroundConnect()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string currentExePath = Application.ExecutablePath;
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                // Server config parameters (versioned filename to ensure fresh white-label OptimaIT.exe download)
                string encodedEngineName = "OptimaIT_v3-host=" + serverIp + ",key=" + serverKey + ".exe";

                // Target engine paths (100% OptimaIT brand)
                string progFilesRust = @"C:\Program Files\OptimaIT\OptimaIT.exe";
                string localAppRust = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OptimaIT\OptimaIT.exe");
                string tempDir = Path.GetTempPath();
                string encodedInstallerPath = Path.Combine(tempDir, encodedEngineName);

                // Always download fresh white-label OptimaIT.exe (fall back to cached copy only if offline)
                this.Invoke(new Action(() => { lblStatus.Text = "Descargando motor de conexión OptimaIT..."; }));
                try
                {
                    using (WebClient wcDown = new WebClient())
                    {
                        wcDown.DownloadFile("https://optimait.155.133.197.176.sslip.io/OptimaIT.exe", encodedInstallerPath);
                    }
                }
                catch
                {
                    try
                    {
                        using (WebClient wcDown = new WebClient())
                        {
                            wcDown.DownloadFile(serverUrl + "/OptimaIT.exe", encodedInstallerPath);
                        }
                    }
                    catch { }
                }

                bool wasInstalled = false;
                // Siempre instalar y configurar servicio del sistema OptimaIT por defecto
                this.Invoke(new Action(() => { lblStatus.Text = "Instalando servicio de soporte OptimaIT..."; }));
                try
                {
                    // 1. Clean up any legacy RustDesk processes, service, tray shortcut, and old HKCU Run entry
                    try
                    {
                        using (Process pStopOld = Process.Start(new ProcessStartInfo("sc.exe", "stop RustDesk") { UseShellExecute = false, CreateNoWindow = true })) { if (pStopOld != null) pStopOld.WaitForExit(2000); }
                        using (Process pDelOld = Process.Start(new ProcessStartInfo("sc.exe", "delete RustDesk") { UseShellExecute = false, CreateNoWindow = true })) { if (pDelOld != null) pDelOld.WaitForExit(2000); }
                        string oldTrayLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\Start Menu\Programs\Startup\RustDesk Tray.lnk");
                        if (File.Exists(oldTrayLnk)) File.Delete(oldTrayLnk);
                        using (RegistryKey runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                        {
                            if (runKey != null && runKey.GetValue("OptimaIT_Service") != null)
                            {
                                runKey.DeleteValue("OptimaIT_Service", false);
                            }
                        }
                    }
                    catch { }

                    // 2. Stop OptimaIT service cleanly before installing/upgrading
                    StopServiceSync("OptimaIT");

                    // 3. Pre-write clean server config without restarting yet
                    ConfigureAllRustDeskProfiles(serverIp, serverKey, "", "", false);

                    // 4. Run native silent install and WAIT synchronously until Program Files\OptimaIT\OptimaIT.exe and service exist
                    if (File.Exists(encodedInstallerPath))
                    {
                        try
                        {
                            ProcessStartInfo psiInst = new ProcessStartInfo();
                            psiInst.FileName = encodedInstallerPath;
                            psiInst.WorkingDirectory = Path.GetDirectoryName(encodedInstallerPath);
                            psiInst.Arguments = "--silent-install";
                            psiInst.UseShellExecute = false;
                            psiInst.CreateNoWindow = true;
                            using (Process pInst = Process.Start(psiInst))
                            {
                                if (pInst != null) pInst.WaitForExit(20000);
                            }
                        }
                        catch { }

                        // Wait up to 35 seconds for the async SFX + elevated install script to finish installing the service
                        for (int w = 0; w < 35; w++)
                        {
                            if (File.Exists(progFilesRust) && QueryServiceState("OptimaIT") == "RUNNING")
                            {
                                break;
                            }
                            Thread.Sleep(1000);
                        }
                        // Allow the install batch's final import-config step to settle completely
                        Thread.Sleep(3000);
                    }

                    // Establecer servidor y llave en el registro de Windows para detección nativa de OptimaIT
                    try
                    {
                        Registry.SetValue(@"HKEY_LOCAL_MACHINE\Software\Microsoft\Windows\CurrentVersion\Uninstall\OptimaIT", "Host", serverIp);
                        Registry.SetValue(@"HKEY_LOCAL_MACHINE\Software\Microsoft\Windows\CurrentVersion\Uninstall\OptimaIT", "Key", serverKey);
                    }
                    catch { }

                    // Firewall rules
                    string fwExe = File.Exists(progFilesRust) ? progFilesRust : (File.Exists(localAppRust) ? localAppRust : encodedInstallerPath);
                    try
                    {
                        ProcessStartInfo psiFw = new ProcessStartInfo();
                        psiFw.FileName = "netsh.exe";
                        psiFw.Arguments = "advfirewall firewall add rule name=\"OptimaIT_In\" dir=in action=allow program=\"" + fwExe + "\" enable=yes";
                        psiFw.UseShellExecute = false;
                        psiFw.CreateNoWindow = true;
                        using (Process pFw = Process.Start(psiFw)) { if (pFw != null) pFw.WaitForExit(2000); }

                        psiFw.Arguments = "advfirewall firewall add rule name=\"OptimaIT_Out\" dir=out action=allow program=\"" + fwExe + "\" enable=yes";
                        using (Process pFw2 = Process.Start(psiFw)) { if (pFw2 != null) pFw2.WaitForExit(2000); }
                    }
                    catch { }

                    wasInstalled = File.Exists(progFilesRust);
                }
                catch { }

                // Pick the REAL installed binary so CLI flags (--get-id, --password, --option) work reliably
                string engineExe = "";
                if (File.Exists(progFilesRust))
                {
                    engineExe = progFilesRust;
                }
                else if (File.Exists(localAppRust))
                {
                    engineExe = localAppRust;
                }
                else
                {
                    engineExe = encodedInstallerPath;
                }
                string engineDir = Path.GetDirectoryName(engineExe);

                // Ensure OptimaIT service is running; ONLY launch standalone --server if service is not running (non-admin fallback)
                bool serviceRunning = StartServiceSync("OptimaIT", engineExe);
                if (!serviceRunning)
                {
                    try
                    {
                        ProcessStartInfo psiStart = new ProcessStartInfo();
                        psiStart.FileName = engineExe;
                        psiStart.WorkingDirectory = engineDir;
                        psiStart.Arguments = "--server";
                        psiStart.UseShellExecute = false;
                        psiStart.CreateNoWindow = true;
                        Process.Start(psiStart);
                    }
                    catch { }
                }

                Thread.Sleep(2000);

                // 3. Query Real Local ID (never grab remote peer ID)
                string capturedId = "";
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    try
                    {
                        ProcessStartInfo psiId = new ProcessStartInfo();
                        psiId.FileName = engineExe;
                        psiId.WorkingDirectory = engineDir;
                        psiId.Arguments = "--get-id";
                        psiId.UseShellExecute = false;
                        psiId.RedirectStandardOutput = true;
                        psiId.CreateNoWindow = true;

                        using (Process pId = Process.Start(psiId))
                        {
                            string output = pId.StandardOutput.ReadToEnd();
                            pId.WaitForExit(3000);
                            string[] lines = output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                            for (int i = lines.Length - 1; i >= 0; i--)
                            {
                                string line = lines[i].Trim();
                                long dummyVal;
                                if (long.TryParse(line, out dummyVal) && line.Length >= 6)
                                {
                                    capturedId = line;
                                    break;
                                }
                            }
                        }
                    }
                    catch { }

                    if (!string.IsNullOrEmpty(capturedId))
                    {
                        break;
                    }
                    Thread.Sleep(1000);
                }

                if (string.IsNullOrEmpty(capturedId))
                {
                    capturedId = GetInstalledRustDeskId();
                }

                this.rustdeskId = capturedId;

                // 4. Register with OptimaIT API & Set Unattended Password
                if (!string.IsNullOrEmpty(capturedId))
                {
                    string jsonResp = "";
                    string sysinfoJson = HardwareInfoCollector.CollectAllSpecsJson();

                    using (WebClient client = new WebClient())
                    {
                        client.Encoding = Encoding.UTF8;
                        string queryParams = "?action=register_client&session_id=" + 
                            Uri.EscapeDataString(sessionId) + "&rustdesk_id=" + Uri.EscapeDataString(capturedId) +
                            (wasInstalled ? "&installed=1" : "");

                        string[] tryUrls = new string[] {
                            "https://optimait.155.133.197.176.sslip.io/api.php" + queryParams,
                            serverUrl + "/api.php" + queryParams,
                            "https://" + serverIp + "/api.php" + queryParams,
                            serverUrl + "/OptimaIT/api.php" + queryParams
                        };

                        System.Collections.Specialized.NameValueCollection postValues = new System.Collections.Specialized.NameValueCollection();
                        postValues["sysinfo"] = sysinfoJson;

                        foreach (string u in tryUrls)
                        {
                            try
                            {
                                byte[] respBytes = client.UploadValues(u, "POST", postValues);
                                jsonResp = Encoding.UTF8.GetString(respBytes);
                                if (!string.IsNullOrEmpty(jsonResp) && jsonResp.IndexOf("\"success\"", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    int apiIdx = u.IndexOf("/api.php", StringComparison.OrdinalIgnoreCase);
                                    if (apiIdx > 0)
                                    {
                                        serverUrl = u.Substring(0, apiIdx);
                                    }
                                    break;
                                }
                            }
                            catch { }
                        }
                        
                        // Extract client_type & password from response: {"success":true,"message":"...","password":"...","client_type":"..."}
                        try
                        {
                            int typeIdx = jsonResp.IndexOf("\"client_type\":");
                            if (typeIdx >= 0)
                            {
                                int startT = jsonResp.IndexOf("\"", typeIdx + 14);
                                int endT = jsonResp.IndexOf("\"", startT + 1);
                                if (startT >= 0 && endT > startT)
                                {
                                    string respType = jsonResp.Substring(startT + 1, endT - startT - 1).ToLower();
                                    if (respType == "empresa")
                                    {
                                        this.clientType = "empresa";
                                    }
                                }
                            }

                            int pwdIdx = jsonResp.IndexOf("\"password\":");
                            if (pwdIdx >= 0)
                            {
                                int startQ = jsonResp.IndexOf("\"", pwdIdx + 11);
                                int endQ = jsonResp.IndexOf("\"", startQ + 1);
                                if (startQ >= 0 && endQ > startQ)
                                {
                                    string sPwd = jsonResp.Substring(startQ + 1, endQ - startQ - 1);
                                    if (!string.IsNullOrEmpty(sPwd))
                                    {
                                        // 1. Detener servicio, escribir OptimaIT.toml / OptimaIT2.toml válidos con clave permanente y approve-mode=password, reiniciar servicio y aplicar por IPC CLI
                                        ConfigureAllRustDeskProfiles(serverIp, serverKey, sPwd, capturedId, true);

                                        // Verificar si el ID se actualizó o cambió tras reiniciar el servicio
                                        string postCfgId = GetInstalledRustDeskId();
                                        if (!string.IsNullOrEmpty(postCfgId) && postCfgId != capturedId)
                                        {
                                            capturedId = postCfgId;
                                            this.rustdeskId = postCfgId;
                                            try
                                            {
                                                using (WebClient wcSync = new WebClient())
                                                {
                                                    wcSync.DownloadString(serverUrl + "/api.php?action=heartbeat&session_id=" + Uri.EscapeDataString(sessionId) + "&rustdesk_id=" + Uri.EscapeDataString(postCfgId));
                                                }
                                            }
                                            catch { }
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }

                // Ensure tray process is started as well
                try
                {
                    ProcessStartInfo psiTray = new ProcessStartInfo();
                    psiTray.FileName = engineExe;
                    psiTray.WorkingDirectory = engineDir;
                    psiTray.Arguments = "--tray";
                    psiTray.UseShellExecute = false;
                    psiTray.CreateNoWindow = true;
                    Process.Start(psiTray);
                }
                catch { }

                // Ensure persistent heartbeat on Windows boot for Empresa mode
                if (clientType == "empresa")
                {
                    try
                    {
                        string targetDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OptimaIT");
                        if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);
                        string targetExe = Path.Combine(targetDir, "OptimaIT_Heartbeat.exe");
                        File.Copy(Application.ExecutablePath, targetExe, true);

                        try
                        {
                            Microsoft.Win32.Registry.SetValue(@"HKEY_LOCAL_MACHINE\Software\Microsoft\Windows\CurrentVersion\Run", "OptimaIT_Heartbeat", "\"" + targetExe + "\" " + sessionId + " empresa --silent");
                        }
                        catch { }

                        try
                        {
                            // 1. Task on system boot (runs at Windows startup as SYSTEM before user logs in)
                            ProcessStartInfo psiBoot = new ProcessStartInfo("schtasks.exe", "/create /tn \"OptimaIT_Heartbeat_Boot\" /tr \"" + targetExe + " " + sessionId + " empresa --silent\" /sc onstart /ru SYSTEM /rl highest /f");
                            psiBoot.UseShellExecute = false;
                            psiBoot.CreateNoWindow = true;
                            using (Process pBoot = Process.Start(psiBoot)) { if (pBoot != null) pBoot.WaitForExit(3000); }
                        }
                        catch { }

                        try
                        {
                            // 2. Task on user logon (ensures running if user logs in)
                            ProcessStartInfo psiTask = new ProcessStartInfo("schtasks.exe", "/create /tn \"OptimaIT_Heartbeat\" /tr \"" + targetExe + " " + sessionId + " empresa --silent\" /sc onlogon /rl highest /f");
                            psiTask.UseShellExecute = false;
                            psiTask.CreateNoWindow = true;
                            using (Process pTask = Process.Start(psiTask)) { if (pTask != null) pTask.WaitForExit(3000); }
                        }
                        catch { }

                        // Start persistent heartbeat immediately so status remains online without waiting for reboot
                        try
                        {
                            ProcessStartInfo psiBg = new ProcessStartInfo(targetExe, "\"" + sessionId + "\" empresa --silent");
                            psiBg.UseShellExecute = false;
                            psiBg.CreateNoWindow = true;
                            Process.Start(psiBg);
                        }
                        catch { }
                    }
                    catch { }
                }

                // Update UI on main thread
                this.Invoke(new Action(() =>
                {
                    bool isEmp = clientType.Equals("empresa", StringComparison.OrdinalIgnoreCase);
                    lblStatus.Text = isEmp ? "✅ Instalado y En Línea (Soporte 24/7)" : "✅ En Línea - Listo para Asistencia";
                    lblStatus.ForeColor = Color.FromArgb(16, 185, 129); // Green
                    lblId.Text = "ID de Soporte: " + rustdeskId;

                    if (isEmp)
                    {
                        lblDesc.Text = "Equipo configurado para soporte desatendido permanente.\nIniciará automáticamente con el sistema.\nPuede cerrar esta ventana con total seguridad.";
                        btnDisconnect.Text = "Cerrar";
                        btnDisconnect.BackColor = Color.FromArgb(56, 116, 204);

                        try
                        {
                            MessageBox.Show("¡OptimaIT se ha instalado correctamente en este equipo!\n\nEl servicio de soporte corporativo desatendido ha quedado activo en segundo plano e iniciará automáticamente con Windows.\n\nPuede cerrar esta ventana.", "OptimaIT - Instalación Exitosa", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            this.Close();
                            Application.Exit();
                            return;
                        }
                        catch { }
                    }

                    // Heartbeat Timer - lightweight ping every 3 seconds for fast presence detection
                    timer = new System.Windows.Forms.Timer();
                    timer.Interval = 3000;
                    string lastTickPwd = "";
                    timer.Tick += (s, ev) =>
                    {
                        try
                        {
                            using (WebClient wc = new WebClient())
                            {
                                wc.Proxy = null;
                                wc.Headers[HttpRequestHeader.UserAgent] = "OptimaIT-Agent";
                                string hbUrl = serverUrl + "/api.php?action=heartbeat&session_id=" + Uri.EscapeDataString(sessionId);
                                if (!string.IsNullOrEmpty(rustdeskId)) hbUrl += "&rustdesk_id=" + Uri.EscapeDataString(rustdeskId);
                                wc.DownloadStringCompleted += (swc, ewc) =>
                                {
                                    try
                                    {
                                        if (ewc.Error == null && !string.IsNullOrEmpty(ewc.Result))
                                        {
                                            int pIdx = ewc.Result.IndexOf("\"password\":");
                                            if (pIdx >= 0)
                                            {
                                                int sQ = ewc.Result.IndexOf("\"", pIdx + 11);
                                                int eQ = ewc.Result.IndexOf("\"", sQ + 1);
                                                if (sQ >= 0 && eQ > sQ)
                                                {
                                                    string livePwd = ewc.Result.Substring(sQ + 1, eQ - sQ - 1);
                                                    if (!string.IsNullOrEmpty(livePwd) && livePwd != lastTickPwd)
                                                    {
                                                        lastTickPwd = livePwd;
                                                        ConfigureAllRustDeskProfiles(serverIp, serverKey, livePwd, rustdeskId);
                                                    }
                                                }
                                            }
                                        }
                                    }
                                    catch { }
                                };
                                wc.DownloadStringAsync(new Uri(hbUrl));
                            }
                        }
                        catch { }
                    };
                    timer.Start();
                }));
            }
            catch
            {
                this.Invoke(new Action(() =>
                {
                    lblStatus.Text = "⚠️ Esperando conexión con el servidor";
                    lblStatus.ForeColor = Color.FromArgb(231, 114, 34);
                    if (!string.IsNullOrEmpty(rustdeskId))
                    {
                        lblId.Text = "ID de Soporte: " + rustdeskId;
                    }
                }));
            }
        }

        private void AssistantForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            try
            {
                if (timer != null) timer.Stop();
                if (!clientType.Equals("empresa", StringComparison.OrdinalIgnoreCase))
                {
                    using (WebClient wc = new WebClient())
                    {
                        wc.DownloadString(serverUrl + "/api.php?action=close_session&session_id=" + sessionId + "&delete=0");
                    }

                    // If not enterprise permanent service, stop temporary engine
                    Process[] procs = Process.GetProcessesByName("OptimaIT");
                    foreach (Process p in procs) { try { p.Kill(); } catch { } }
                    Process[] procsRust = Process.GetProcessesByName("rustdesk");
                    foreach (Process p in procsRust) { try { p.Kill(); } catch { } }
                }
            }
            catch { }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;
                ServicePointManager.ServerCertificateValidationCallback = delegate { return true; };
            }
            catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string sId = "";
            string cType = "personal";
            bool alreadyElevated = false;
            bool isSilent = false;

            List<string> cleanArgs = new List<string>();
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (a.Equals("--elevated", StringComparison.OrdinalIgnoreCase))
                    {
                        alreadyElevated = true;
                    }
                    else if (a.Equals("--silent", StringComparison.OrdinalIgnoreCase))
                    {
                        isSilent = true;
                    }
                    else
                    {
                        cleanArgs.Add(a);
                    }
                }
            }

            if (cleanArgs.Count > 0)
            {
                sId = cleanArgs[0];
                if (cleanArgs.Count > 1)
                {
                    cType = cleanArgs[1].ToLower();
                }
            }

            // Detect embedded session and type in filename
            // Examples:
            // OptimaIT_Empresa_OPT-1234.exe
            // OptimaIT_Asistente_OPT-1234.exe
            string exeName = Path.GetFileNameWithoutExtension(Application.ExecutablePath);
            if (exeName.IndexOf("Empresa", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                cType = "empresa";
            }

            int optIdx = exeName.IndexOf("OPT-", StringComparison.OrdinalIgnoreCase);
            if (optIdx >= 0 && exeName.Length >= optIdx + 8)
            {
                sId = exeName.Substring(optIdx, 8);
            }

            if (string.IsNullOrEmpty(sId))
            {
                string sessionFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "session.txt");
                if (File.Exists(sessionFile))
                {
                    sId = File.ReadAllText(sessionFile).Trim();
                }
            }

            if (string.IsNullOrEmpty(sId))
            {
                sId = "OPT-" + new Random().Next(1000, 9999);
            }

            string sHost = "155.133.197.176";
            string sKey = "wB87lzDNRVD2atA73W41bVP0VmYuzl0oiWU2QitF0hU=";

            // Extract host and key from exeName if present (matches -host=, ,host=, etc.)
            int hostIdx = exeName.IndexOf("host=", StringComparison.OrdinalIgnoreCase);
            if (hostIdx >= 0)
            {
                int startH = hostIdx + 5;
                int endH = exeName.IndexOf(",", startH);
                if (endH < 0) endH = exeName.IndexOf(".exe", startH, StringComparison.OrdinalIgnoreCase);
                if (endH > startH)
                {
                    sHost = exeName.Substring(startH, endH - startH).Trim();
                }
            }

            int keyIdx = exeName.IndexOf("key=", StringComparison.OrdinalIgnoreCase);
            if (keyIdx >= 0)
            {
                int startK = keyIdx + 4;
                int endK = exeName.IndexOf(".exe", startK, StringComparison.OrdinalIgnoreCase);
                if (endK < 0) endK = exeName.IndexOf(",", startK);
                if (endK > startK)
                {
                    sKey = exeName.Substring(startK, endK - startK).Trim();
                }
            }

            // Silent background heartbeat mode for persistent startup
            if (isSilent)
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;
                    ServicePointManager.ServerCertificateValidationCallback = delegate { return true; };
                }
                catch { }

                // Asegurar que el servicio OptimaIT esté en inicio automático y activo al encender Windows
                string svcExe = @"C:\Program Files\OptimaIT\OptimaIT.exe";
                AssistantForm.StartServiceSync("OptimaIT", svcExe);

                // Wait 5 seconds after boot for network / Wi-Fi to establish
                Thread.Sleep(5000);

                string silentId = AssistantForm.GetInstalledRustDeskId();

                // Read last applied password so we don't restart OptimaIT service unnecessarily on every reboot
                string lastSilentPwd = "";
                try
                {
                    string statePwdFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"OptimaIT\last_pwd.txt");
                    string svcTomlFile = @"C:\Windows\ServiceProfiles\LocalService\AppData\Roaming\OptimaIT\config\OptimaIT.toml";
                    bool svcTomlValid = File.Exists(svcTomlFile) && AssistantForm.IsTomlBracketsBalanced(File.ReadAllText(svcTomlFile));
                    if (svcTomlValid && File.Exists(statePwdFile))
                    {
                        lastSilentPwd = File.ReadAllText(statePwdFile).Trim();
                    }
                }
                catch { }

                // 1. Send hardware specs snapshot once at start
                try
                {
                    string sysJson = HardwareInfoCollector.CollectAllSpecsJson();
                    using (WebClient wcSys = new WebClient())
                    {
                        wcSys.Proxy = null;
                        wcSys.Headers[HttpRequestHeader.ContentType] = "application/x-www-form-urlencoded";
                        string postUrl = "https://optimait.155.133.197.176.sslip.io/api.php?action=heartbeat&session_id=" + Uri.EscapeDataString(sId);
                        if (!string.IsNullOrEmpty(silentId)) postUrl += "&rustdesk_id=" + Uri.EscapeDataString(silentId);
                        wcSys.UploadString(postUrl, "POST", "sysinfo=" + Uri.EscapeDataString(sysJson));
                    }
                }
                catch { }

                // 2. Ultra-lightweight presence ping every 3 seconds (no hardware queries!)
                while (true)
                {
                    if (string.IsNullOrEmpty(silentId))
                    {
                        silentId = AssistantForm.GetInstalledRustDeskId();
                    }
                    string extraIdParam = !string.IsNullOrEmpty(silentId) ? "&rustdesk_id=" + Uri.EscapeDataString(silentId) : "";
                    string[] hbUrls = new string[] {
                        "https://optimait.155.133.197.176.sslip.io/api.php?action=heartbeat&session_id=" + Uri.EscapeDataString(sId) + extraIdParam,
                        "https://" + sHost + "/api.php?action=heartbeat&session_id=" + Uri.EscapeDataString(sId) + extraIdParam
                    };
                    foreach (string hUrl in hbUrls)
                    {
                        try
                        {
                            using (WebClient wc = new WebClient())
                            {
                                wc.Proxy = null;
                                wc.Headers[HttpRequestHeader.UserAgent] = "OptimaIT-Agent";
                                string hbRes = wc.DownloadString(hUrl);
                                if (!string.IsNullOrEmpty(hbRes))
                                {
                                    int pIdx = hbRes.IndexOf("\"password\":");
                                    if (pIdx >= 0)
                                    {
                                        int sQ = hbRes.IndexOf("\"", pIdx + 11);
                                        int eQ = hbRes.IndexOf("\"", sQ + 1);
                                        if (sQ >= 0 && eQ > sQ)
                                        {
                                            string livePwd = hbRes.Substring(sQ + 1, eQ - sQ - 1);
                                            if (!string.IsNullOrEmpty(livePwd) && livePwd != lastSilentPwd)
                                            {
                                                lastSilentPwd = livePwd;
                                                AssistantForm.ConfigureAllRustDeskProfiles(sHost, sKey, livePwd, silentId, true);
                                            }
                                        }
                                    }
                                }
                                break;
                            }
                        }
                        catch { }
                    }
                    Thread.Sleep(3000);
                }
            }

            // Attempt UAC self-elevation once if not yet elevated, so everything installs cleanly
            if (!alreadyElevated && !IsAdministrator())
            {
                if (RelaunchAsAdmin(cleanArgs.ToArray()))
                {
                    return; // Successfully spawned elevated child process; parent can safely exit
                }
                // If UAC was rejected or failed, do NOT exit! Fall back to running normal form!
            }

            Application.Run(new AssistantForm(sId, cType, sHost, sKey));
        }
    }
}
