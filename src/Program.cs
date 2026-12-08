// 一键声音模式 v2.7（回退修复：核心路由指派回 v2.4 已验证行为 + 耳机硬优先于外放 + 禁用设备默认关；保留双模式/自动更新/Logo/等比例自适应） — Voicemeeter Banana 双模式切换（翻译 / 正常）
// C# WinForms, .NET Framework, 零第三方依赖。Remote API / CoreAudio 全部手写互操作。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VoiceModeSwitcher
{
    public static class Log
    {
        private static readonly object LockObj = new object();
        public static string LogPath;
        public static void Init(string dir)
        {
            try { Directory.CreateDirectory(dir); LogPath = Path.Combine(dir, "voice-mode-switcher.log"); }
            catch { LogPath = null; }
        }
        public static void Write(string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + msg;
            lock (LockObj)
            {
                try { if (LogPath != null) File.AppendAllText(LogPath, line + "\r\n", Encoding.UTF8); } catch { }
            }
        }
    }

    public enum VoiceMode { Translate = 0, Normal = 1, Share = 2 }

    public class Controls
    {
        public bool MyOn = true;
        public double MyGain = 0;
        public bool WebOn = false;       // 网页声给对方（按模式存，见 AppConfig.WebOnByMode）
        public double WebGain = -8;
        public bool OtherOn = true;
        public double OtherGain = 0;
        public bool MonitorEnglish = true;
    }

    public class AppConfig
    {
        public string MicName = "", MicHardwareId = "";
        public string SpeakerName = "", SpeakerHardwareId = "";
        public string TranslatorExe = "SpeechTranslate.exe"; // 翻译软件固定为 SpeechTranslate，自动匹配进程
        public string TranslatorConfigPath = ""; // 诊断学习/强证据锁定到的 SpeechTranslate 真实配置文件
        public string CableRenderName = "", CableCaptureName = ""; // 虚拟线成对选择结果（Messenger输入 ↔ Strip2 输入，同一套）
        public VoiceMode Mode = VoiceMode.Normal;
        public bool MyOn = true; public double MyGain = 0;
        public double WebGain = -8;
        public bool[] WebOnByMode = new bool[] { false, false, true };
        public bool OtherOn = true; public double OtherGain = 0;
        public bool MonitorEnglish = true;
        public bool WizardDone = false;
        public bool AutoStart = false; // 开机自启（托盘常驻自动指派），默认关
        public bool AutoUpdate = true; // 自动更新（每天检查 GitHub 新版），默认开
        public long LastUpdateCheckTicks = 0; // 上次检查更新时间（UTC ticks，0=没查过）
        public string PrevDefaultRenderId = "", PrevDefaultCaptureId = "";
        public bool DefaultsSaved = false;
        public int MainWinX = 0, MainWinY = 0, MainWinW = 0, MainWinH = 0; // 主窗口大小位置（0=未保存，自动适配屏幕）
        public int WizardWinX = 0, WizardWinY = 0, WizardWinW = 0, WizardWinH = 0;

        public Controls ToControls()
        {
            return new Controls
            {
                MyOn = MyOn, MyGain = MyGain,
                WebOn = WebOnByMode[(int)Mode], WebGain = WebGain,
                OtherOn = OtherOn, OtherGain = OtherGain,
                MonitorEnglish = MonitorEnglish
            };
        }

        public static string ConfigDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiceModeSwitcher"); }
        }
        public static string ConfigPath { get { return Path.Combine(ConfigDir, "config.ini"); } }

        public void Save() { SaveTo(ConfigPath); }
        public void SaveTo(string path)
        {
            var sb = new StringBuilder();
            Action<string, string> w = (k, v) => sb.AppendLine(k + "=" + (v ?? ""));
            w("MicName", MicName); w("MicHardwareId", MicHardwareId);
            w("SpeakerName", SpeakerName); w("SpeakerHardwareId", SpeakerHardwareId);
            w("TranslatorExe", TranslatorExe);
            w("TranslatorConfigPath", TranslatorConfigPath);
            w("CableRenderName", CableRenderName); w("CableCaptureName", CableCaptureName);
            w("Mode", ((int)Mode).ToString());
            w("MyOn", MyOn ? "1" : "0"); w("MyGain", MyGain.ToString(CultureInfo.InvariantCulture));
            w("WebGain", WebGain.ToString(CultureInfo.InvariantCulture));
            w("WebOnTranslate", WebOnByMode[0] ? "1" : "0");
            w("WebOnNormal", WebOnByMode[1] ? "1" : "0");
            w("WebOnShare", WebOnByMode[2] ? "1" : "0");
            w("OtherOn", OtherOn ? "1" : "0"); w("OtherGain", OtherGain.ToString(CultureInfo.InvariantCulture));
            w("MonitorEnglish", MonitorEnglish ? "1" : "0");
            w("WizardDone", WizardDone ? "1" : "0");
            w("AutoStart", AutoStart ? "1" : "0");
            w("AutoUpdate", AutoUpdate ? "1" : "0");
            w("LastUpdateCheckTicks", LastUpdateCheckTicks.ToString());
            w("PrevDefaultRenderId", PrevDefaultRenderId);
            w("PrevDefaultCaptureId", PrevDefaultCaptureId);
            w("DefaultsSaved", DefaultsSaved ? "1" : "0");
            w("MainWinX", MainWinX.ToString()); w("MainWinY", MainWinY.ToString());
            w("MainWinW", MainWinW.ToString()); w("MainWinH", MainWinH.ToString());
            w("WizardWinX", WizardWinX.ToString()); w("WizardWinY", WizardWinY.ToString());
            w("WizardWinW", WizardWinW.ToString()); w("WizardWinH", WizardWinH.ToString());
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }
        public static AppConfig Load() { return LoadFrom(ConfigPath); }
        public static AppConfig LoadFrom(string path)
        {
            var c = new AppConfig();
            try
            {
                if (!File.Exists(path)) return c;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    double d; int n;
                    switch (k)
                    {
                        case "MicName": c.MicName = v; break;
                        case "MicHardwareId": c.MicHardwareId = v; break;
                        case "SpeakerName": c.SpeakerName = v; break;
                        case "SpeakerHardwareId": c.SpeakerHardwareId = v; break;
                        case "TranslatorExe": c.TranslatorExe = v; break;
                        case "TranslatorConfigPath": c.TranslatorConfigPath = v; break;
                        case "CableRenderName": c.CableRenderName = v; break;
                        case "CableCaptureName": c.CableCaptureName = v; break;
                        case "Mode": if (int.TryParse(v, out n) && n >= 0 && n <= 2) c.Mode = (VoiceMode)n; break;
                        case "MyOn": c.MyOn = v == "1"; break;
                        case "MyGain": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) c.MyGain = d; break;
                        case "WebGain": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) c.WebGain = d; break;
                        case "WebOnTranslate": c.WebOnByMode[0] = v == "1"; break;
                        case "WebOnNormal": c.WebOnByMode[1] = v == "1"; break;
                        case "WebOnShare": c.WebOnByMode[2] = v == "1"; break;
                        case "OtherOn": c.OtherOn = v == "1"; break;
                        case "OtherGain": if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) c.OtherGain = d; break;
                        case "MonitorEnglish": c.MonitorEnglish = v == "1"; break;
                        case "WizardDone": c.WizardDone = v == "1"; break;
                        case "AutoStart": c.AutoStart = v == "1"; break;
                        case "AutoUpdate": c.AutoUpdate = v == "1"; break;
                        case "LastUpdateCheckTicks": long lt; if (long.TryParse(v, out lt)) c.LastUpdateCheckTicks = lt; break;
                        case "PrevDefaultRenderId": c.PrevDefaultRenderId = v; break;
                        case "PrevDefaultCaptureId": c.PrevDefaultCaptureId = v; break;
                        case "DefaultsSaved": c.DefaultsSaved = v == "1"; break;
                        case "MainWinX": if (int.TryParse(v, out n)) c.MainWinX = n; break;
                        case "MainWinY": if (int.TryParse(v, out n)) c.MainWinY = n; break;
                        case "MainWinW": if (int.TryParse(v, out n)) c.MainWinW = n; break;
                        case "MainWinH": if (int.TryParse(v, out n)) c.MainWinH = n; break;
                        case "WizardWinX": if (int.TryParse(v, out n)) c.WizardWinX = n; break;
                        case "WizardWinY": if (int.TryParse(v, out n)) c.WizardWinY = n; break;
                        case "WizardWinW": if (int.TryParse(v, out n)) c.WizardWinW = n; break;
                        case "WizardWinH": if (int.TryParse(v, out n)) c.WizardWinH = n; break;
                    }
                }
            }
            catch (Exception ex) { Log.Write("读取配置失败: " + ex.Message); }
            if (string.IsNullOrEmpty(c.TranslatorExe)) c.TranslatorExe = "SpeechTranslate.exe";
            // v2.5 双模式迁移：旧共享模式 = 正常模式 + 网页声音给对方开关开
            if (c.Mode == VoiceMode.Share)
            {
                c.Mode = VoiceMode.Normal;
                c.WebOnByMode[1] = true;
                Log.Write("旧配置共享模式已迁移为正常模式+网页声音给对方开");
            }
            return c;
        }
    }

    public class DeviceInfo
    {
        public string Name = "";
        public string HardwareId = "";
        public int Type;        // 1=MME 3=WDM 4=KS 5=ASIO
        public bool IsInput;
        public override string ToString() { return Name; }
        public string TypeName
        {
            get { return Type == 3 ? "WDM" : Type == 1 ? "MME" : Type == 4 ? "KS" : Type == 5 ? "ASIO" : Type.ToString(); }
        }
    }

    public static class DeviceMatcher
    {
        private static readonly string[] VirtualKeywords = new string[]
        {
            "voicemeeter", "vb-audio", "virtual audio cable", "line 1", "line 2", "cable input", "cable output",
            "voicemod", "virtual", "虚拟"
        };
        public static bool IsVirtual(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.Trim().ToLowerInvariant();
            // Voicemeeter 枚举会把 VB-Cable 播放端截断成裸「线路」，它不是真耳机/音箱，
            // 绝不能进耳机候选（v1.6 真机：耳机下拉显示「线路」与结果不一致）。
            if (n == "线路" || n.StartsWith("线路 ") || n.StartsWith("线路(") || n.StartsWith("线路（")) return true;
            foreach (string k in VirtualKeywords) if (n.Contains(k)) return true;
            return false;
        }
        public static bool NameContains(string name, string keyword)
        {
            return !string.IsNullOrEmpty(name) && name.ToLowerInvariant().Contains(keyword.ToLowerInvariant());
        }
        // 优先 HardwareId，其次同名+WDM，再名称模糊（去掉序号前缀后包含关系）。找不到返回 null。
        public static DeviceInfo Match(List<DeviceInfo> devices, string savedName, string savedHardwareId)
        {
            if (devices == null || devices.Count == 0) return null;
            if (!string.IsNullOrEmpty(savedHardwareId))
            {
                // HardwareId 可能多台设备共用（同一驱动），必须与保存的名字对得上才认，
                // 否则会把耳机下拉同步到别的设备上（v1.6 真机 bug）。
                DeviceInfo best = null;
                foreach (DeviceInfo d in devices)
                {
                    if (!string.Equals(d.HardwareId, savedHardwareId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.IsNullOrEmpty(savedName))
                    {
                        string dc = CoreName(d.Name), sc = CoreName(savedName);
                        bool nameOk = dc == sc || (dc.Length >= 4 && sc.Length >= 4 &&
                            (dc.Contains(sc) || sc.Contains(dc)));
                        if (!nameOk) continue;
                    }
                    if (d.Type == 3) return d;
                    if (best == null) best = d;
                }
                if (best != null) return best;
            }
            if (!string.IsNullOrEmpty(savedName))
            {
                DeviceInfo best = null;
                foreach (DeviceInfo d in devices)
                    if (string.Equals(d.Name, savedName, StringComparison.OrdinalIgnoreCase))
                    { if (d.Type == 3) return d; if (best == null) best = d; }
                // 同名只有非 WDM 时，再看模糊匹配有没有 WDM 版（序号变化场景）
                string core = CoreName(savedName);
                foreach (DeviceInfo d in devices)
                {
                    string dc = CoreName(d.Name);
                    if (core.Length >= 4 && (dc.Contains(core) || core.Contains(dc)))
                    { if (d.Type == 3) return d; if (best == null) best = d; }
                }
                if (best != null) return best;
            }
            return null;
        }
        // 去掉 "耳机 (2- USB Audio)" 里的序号，留核心名做模糊匹配
        public static string CoreName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string n = name.ToLowerInvariant();
            n = System.Text.RegularExpressions.Regex.Replace(n, @"\(\s*\d+\s*-\s*", "(");
            n = System.Text.RegularExpressions.Regex.Replace(n, @"^\s*\d+\s*-\s*", "");
            return n.Trim();
        }
        public static DeviceInfo FindByKeyword(List<DeviceInfo> devices, string keyword, int preferType)
        {
            DeviceInfo best = null;
            foreach (DeviceInfo d in devices)
                if (NameContains(d.Name, keyword))
                { if (d.Type == preferType) return d; if (best == null) best = d; }
            return best;
        }
        // 真实设备候选：非虚拟、优先 WDM、同名去重（WDM 优先保留）
        public static List<DeviceInfo> RealCandidates(List<DeviceInfo> devices)
        {
            var map = new Dictionary<string, DeviceInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (DeviceInfo d in devices)
            {
                if (IsVirtual(d.Name)) continue;
                // 同一物理设备 WDM/MME/KS 会枚举出多条，名字还可能被截断；按 HardwareId+名字合并。
                // HardwareId 可能多台共用（同一驱动），名字完全不同就不能并成一台，
                // 否则耳机候选只剩一台、下拉同步错位（v1.6 真机 bug）。
                string key = !string.IsNullOrEmpty(d.HardwareId)
                    ? "hid:" + d.HardwareId + "|" + CoreName(d.Name) : "name:" + d.Name;
                DeviceInfo old;
                if (!map.TryGetValue(key, out old))
                {
                    // 同 HardwareId、名字互为包含（截断版）也合并，保留名字更完整的
                    string mergeKey = null;
                    if (!string.IsNullOrEmpty(d.HardwareId))
                        foreach (KeyValuePair<string, DeviceInfo> kv in map)
                        {
                            if (!string.Equals(kv.Value.HardwareId, d.HardwareId, StringComparison.OrdinalIgnoreCase)) continue;
                            string a = CoreName(kv.Value.Name), b = CoreName(d.Name);
                            if (a.Length >= 2 && b.Length >= 2 && (a.Contains(b) || b.Contains(a)))
                            { mergeKey = kv.Key; break; }
                        }
                    if (mergeKey == null) { map[key] = d; continue; }
                    key = mergeKey; old = map[key];
                }
                bool better = (d.Type == 3 && old.Type != 3) ||
                              (d.Type == old.Type && d.Name.Length > old.Name.Length);
                if (better) map[key] = d;
            }
            // 再按名字去重（无 HardwareId 时的兜底），同样优先 WDM
            var byName = new Dictionary<string, DeviceInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (DeviceInfo d in map.Values)
            {
                DeviceInfo old;
                if (!byName.TryGetValue(d.Name, out old) || (d.Type == 3 && old.Type != 3)) byName[d.Name] = d;
            }
            var list = new List<DeviceInfo>(byName.Values);
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        // 显示器/HDMI 类音箱：自动选耳机时必须避开（如 CQ27G2S (NVIDIA High Definition Audio)）
        public static bool IsDisplaySpeaker(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            string[] keys = { "nvidia", "hdmi", "display audio", "monitor", "显示器", "intel(r) display", "intel display" };
            foreach (string k in keys) if (n.Contains(k)) return true;
            return false;
        }
        public static bool IsHeadphone(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            string[] keys = { "耳机", "耳麦", "headphone", "headphones", "headset", "earphone", "earbuds", "airpods", "edifier", "hands-free", "hands free", "bluetooth", "蓝牙", "buds" };
            foreach (string k in keys) if (n.Contains(k)) return true;
            return false;
        }
        private static bool SameDeviceName(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            string ca = CoreName(a), cb = CoreName(b);
            return ca == cb || (ca.Length >= 4 && cb.Contains(ca)) || (cb.Length >= 4 && ca.Contains(cb));
        }
        // 设备名是否指同一台（序号前缀/截断差异容忍），A1 健康判定与读回验证共用
        public static bool NamesMatch(string a, string b) { return SameDeviceName(a, b); }
        public static bool NameInList(string name, List<string> names)
        {
            if (string.IsNullOrEmpty(name) || names == null) return false;
            foreach (string n in names) if (SameDeviceName(name, n)) return true;
            return false;
        }
        // ---- v2.0 多设备选择：透明评分 + 耳麦配对 + 拿不准先确认 ----
        public class ScoredDevice
        {
            public DeviceInfo Device;
            public int Score;
            public List<string> Reasons = new List<string>();
            public string ReasonText { get { return string.Join("、", Reasons.ToArray()); } }
        }
        public class PairSelection
        {
            public DeviceInfo Mic;
            public DeviceInfo Speaker;
            public List<ScoredDevice> MicCandidates = new List<ScoredDevice>();
            public List<ScoredDevice> SpeakerCandidates = new List<ScoredDevice>();
            public int PairBonus;
            public string PairReason = "";
            public int Margin = int.MaxValue;
            public bool NeedsConfirmation;
            public string ConfirmationReason = "";
            public bool UsedSavedMic;
            public bool UsedSavedSpeaker;
        }

        private static bool IsSavedDevice(DeviceInfo d, string savedName, string savedHardwareId)
        {
            if (d == null) return false;
            bool hidOk = !string.IsNullOrEmpty(savedHardwareId) &&
                string.Equals(d.HardwareId, savedHardwareId, StringComparison.OrdinalIgnoreCase);
            bool nameOk = !string.IsNullOrEmpty(savedName) && SameDeviceName(d.Name, savedName);
            // HardwareId 可能多台共用，必须名字也对得上；无 HardwareId 时同名即可。
            return nameOk && (string.IsNullOrEmpty(savedHardwareId) || hidOk || string.IsNullOrEmpty(d.HardwareId));
        }
        private static bool IsActiveEndpoint(DeviceInfo d, List<string> activeNames)
        {
            if (activeNames == null || activeNames.Count == 0) return true; // 没拿到名单时不误判断开
            foreach (string n in activeNames) if (SameDeviceName(d.Name, n)) return true;
            return false;
        }
        public static ScoredDevice ScoreMic(DeviceInfo d, string systemDefaultName,
            string savedName, string savedHardwareId, List<string> activeNames)
        { return ScoreMic(d, systemDefaultName, savedName, savedHardwareId, activeNames, PcKind.Unknown); }
        public static ScoredDevice ScoreMic(DeviceInfo d, string systemDefaultName,
            string savedName, string savedHardwareId, List<string> activeNames, PcKind pcKind)
        {
            var r = new ScoredDevice { Device = d };
            string n = d.Name.ToLowerInvariant();
            if (IsSavedDevice(d, savedName, savedHardwareId)) { r.Score += 1000; r.Reasons.Add("以前确认过这台"); }
            if (SameDeviceName(d.Name, systemDefaultName)) { r.Score += 100; r.Reasons.Add("系统默认麦克风"); }
            if (n.Contains("麦克风阵列") || n.Contains("microphone array"))
            {
                r.Score += 70; r.Reasons.Add("麦克风阵列");
                if (pcKind == PcKind.Laptop) { r.Score += 60; r.Reasons.Add("笔记本自带阵列优先"); }
                if (pcKind == PcKind.Desktop) { r.Score -= 40; r.Reasons.Add("台式机优先外接麦，阵列降优先级"); }
            }
            if (pcKind == PcKind.Desktop && n.Contains("usb")) { r.Score += 40; r.Reasons.Add("台式机外接/USB麦优先"); }
            if (pcKind == PcKind.Desktop && IsHeadphone(d.Name)) { r.Score += 25; r.Reasons.Add("台式机耳麦优先"); }
            if (IsHeadphone(d.Name)) { r.Score += 45; r.Reasons.Add("耳麦麦克风"); }
            if (n.Contains("麦克风") || n.Contains("microphone") || n.Contains("mic")) { r.Score += 25; r.Reasons.Add("名称是麦克风"); }
            if (n.Contains("usb")) { r.Score += 10; r.Reasons.Add("USB 设备"); }
            if (n.Contains("bluetooth") || n.Contains("蓝牙") || n.Contains("hands-free") || n.Contains("hands free"))
            { r.Score += 10; r.Reasons.Add("蓝牙耳麦"); }
            if (n.Contains("camera") || n.Contains("webcam") || n.Contains("摄像头") || n.Contains("monitor") || n.Contains("显示器"))
            { r.Score -= 40; r.Reasons.Add("摄像头/显示器麦克风，降优先级"); }
            if (d.Type == 3) { r.Score += 5; r.Reasons.Add("WDM 驱动"); }
            if (activeNames != null && activeNames.Count > 0)
            {
                if (IsActiveEndpoint(d, activeNames)) { r.Score += 15; r.Reasons.Add("已连接"); }
                else { r.Score -= 80; r.Reasons.Add("未在已连接设备里，可能已断开"); }
            }
            if (r.Reasons.Count == 0) r.Reasons.Add("普通真实麦克风");
            return r;
        }
        public static ScoredDevice ScoreSpeaker(DeviceInfo d, string systemDefaultName,
            string savedName, string savedHardwareId, List<string> activeNames)
        {
            var r = new ScoredDevice { Device = d };
            string n = d.Name.ToLowerInvariant();
            if (IsSavedDevice(d, savedName, savedHardwareId)) { r.Score += 1000; r.Reasons.Add("以前确认过这台"); }
            if (IsHeadphone(d.Name)) { r.Score += 100; r.Reasons.Add("耳机/耳麦"); }
            if (SameDeviceName(d.Name, systemDefaultName)) { r.Score += 45; r.Reasons.Add("系统默认输出"); }
            if (n.Contains("扬声器") || n.Contains("音箱") || n.Contains("speaker")) { r.Score += 10; r.Reasons.Add("扬声器/音箱"); }
            if (n.Contains("usb")) { r.Score += 10; r.Reasons.Add("USB 设备"); }
            if (n.Contains("bluetooth") || n.Contains("蓝牙") || n.Contains("hands-free") || n.Contains("hands free"))
            { r.Score += 10; r.Reasons.Add("蓝牙耳机"); }
            if (d.Type == 3) { r.Score += 5; r.Reasons.Add("WDM 驱动"); }
            if (IsDisplaySpeaker(d.Name)) { r.Score -= 3000; r.Reasons.Add("显示器/HDMI 音箱，排除优先"); }
            // v2.7 回退修复：外放音箱（笔记本 Speaker 等）绝不排在已连接耳机前面，
            // 哪怕它以前确认过或是系统默认；只有外放可选时才兜底并警告回音。
            if (!IsHeadphone(d.Name) && !IsDisplaySpeaker(d.Name))
            { r.Score -= 2000; r.Reasons.Add("外放音箱会回环，耳机优先、只作最后兜底"); }
            if (activeNames != null && activeNames.Count > 0)
            {
                if (IsActiveEndpoint(d, activeNames)) { r.Score += 15; r.Reasons.Add("已连接"); }
                else { r.Score -= 80; r.Reasons.Add("未在已连接设备里，可能已断开"); }
            }
            if (r.Reasons.Count == 0) r.Reasons.Add("普通真实输出设备");
            return r;
        }
        private static List<string> DistinctiveTokens(string name)
        {
            string n = CoreName(name);
            string[] generic = { "麦克风", "阵列", "耳机", "耳麦", "扬声器", "音箱", "microphone", "array",
                "headphone", "headphones", "headset", "earphone", "earbuds", "speaker", "speakers",
                "hands-free", "hands", "free", "stereo", "audio", "device", "usb", "bluetooth", "蓝牙",
                "realtek", "intel", "nvidia", "high", "definition", "digital", "适用于", "数字" };
            foreach (string g in generic) n = n.Replace(g, " ");
            var tokens = new List<string>();
            foreach (string raw in System.Text.RegularExpressions.Regex.Split(n, @"[^a-z0-9\u4e00-\u9fff]+"))
            {
                string t = raw.Trim();
                if (t.Length >= 3 && !tokens.Contains(t)) tokens.Add(t);
                else if (t.Length >= 2 && System.Text.RegularExpressions.Regex.IsMatch(t, @"\d") && !tokens.Contains(t)) tokens.Add(t);
            }
            return tokens;
        }
        // 同一 USB/蓝牙耳麦的麦克风与耳机成对加分：同 HardwareId、括号内同名、或共享品牌/型号词。
        public static int PairBonus(DeviceInfo mic, DeviceInfo speaker, out string reason)
        {
            reason = "";
            if (mic == null || speaker == null) return 0;
            if (!string.IsNullOrEmpty(mic.HardwareId) &&
                string.Equals(mic.HardwareId, speaker.HardwareId, StringComparison.OrdinalIgnoreCase) &&
                IsHeadphone(mic.Name) && IsHeadphone(speaker.Name))
            { reason = "同一耳麦的麦克风和耳机成对"; return 140; }
            var micTokens = DistinctiveTokens(mic.Name);
            var spkTokens = DistinctiveTokens(speaker.Name);
            var shared = new List<string>();
            foreach (string t in micTokens) if (spkTokens.Contains(t)) shared.Add(t);
            if (shared.Count > 0 && (IsHeadphone(mic.Name) || IsHeadphone(speaker.Name)))
            {
                reason = "同一耳麦成对（共同标识 " + string.Join("/", shared.ToArray()) + "）";
                return shared.Count >= 2 ? 190 : 160;
            }
            string mn = mic.Name.ToLowerInvariant(), sn = speaker.Name.ToLowerInvariant();
            bool micBt = mn.Contains("bluetooth") || mn.Contains("蓝牙") || mn.Contains("hands-free");
            bool spkBt = sn.Contains("bluetooth") || sn.Contains("蓝牙") || sn.Contains("hands-free");
            if (micBt && spkBt && IsHeadphone(mic.Name) && IsHeadphone(speaker.Name))
            { reason = "蓝牙耳麦的麦克风和耳机成对"; return 80; }
            return 0;
        }
        private static List<ScoredDevice> ScoreAll(List<DeviceInfo> candidates, bool mic,
            string systemDefaultName, string savedName, string savedHardwareId, List<string> activeNames)
        { return ScoreAll(candidates, mic, systemDefaultName, savedName, savedHardwareId, activeNames, PcKind.Unknown); }
        private static List<ScoredDevice> ScoreAll(List<DeviceInfo> candidates, bool mic,
            string systemDefaultName, string savedName, string savedHardwareId, List<string> activeNames, PcKind pcKind)
        {
            var list = new List<ScoredDevice>();
            if (candidates != null)
                foreach (DeviceInfo d in candidates)
                {
                    if (IsVirtual(d.Name)) continue;
                    list.Add(mic ? ScoreMic(d, systemDefaultName, savedName, savedHardwareId, activeNames, pcKind)
                                 : ScoreSpeaker(d, systemDefaultName, savedName, savedHardwareId, activeNames));
                }
            list.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score)
                : string.Compare(a.Device.Name, b.Device.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }
        // 多设备整套选择：评分透明；前两名组合接近时要求确认一次，明显领先才全自动。
        public static PairSelection SelectPair(List<DeviceInfo> micCandidates, List<DeviceInfo> speakerCandidates,
            string defaultMicName, string defaultSpeakerName,
            string savedMicName, string savedMicHardwareId,
            string savedSpeakerName, string savedSpeakerHardwareId,
            List<string> activeMicNames, List<string> activeSpeakerNames)
        {
            return SelectPair(micCandidates, speakerCandidates, defaultMicName, defaultSpeakerName,
                savedMicName, savedMicHardwareId, savedSpeakerName, savedSpeakerHardwareId,
                activeMicNames, activeSpeakerNames, PcKind.Unknown);
        }
        public static PairSelection SelectPair(List<DeviceInfo> micCandidates, List<DeviceInfo> speakerCandidates,
            string defaultMicName, string defaultSpeakerName,
            string savedMicName, string savedMicHardwareId,
            string savedSpeakerName, string savedSpeakerHardwareId,
            List<string> activeMicNames, List<string> activeSpeakerNames, PcKind pcKind)
        {
            var result = new PairSelection();
            result.MicCandidates = ScoreAll(micCandidates, true, defaultMicName, savedMicName, savedMicHardwareId, activeMicNames, pcKind);
            result.SpeakerCandidates = ScoreAll(speakerCandidates, false, defaultSpeakerName, savedSpeakerName, savedSpeakerHardwareId, activeSpeakerNames);
            if (result.MicCandidates.Count == 0 || result.SpeakerCandidates.Count == 0) return result;

            int bestTotal = int.MinValue, secondTotal = int.MinValue;
            ScoredDevice bestMic = null, bestSpeaker = null;
            int bestPair = 0; string bestPairReason = "";
            foreach (ScoredDevice m in result.MicCandidates)
                foreach (ScoredDevice sp in result.SpeakerCandidates)
                {
                    string pairReason;
                    int pair = PairBonus(m.Device, sp.Device, out pairReason);
                    int total = m.Score + sp.Score + pair;
                    if (total > bestTotal)
                    {
                        secondTotal = bestTotal; bestTotal = total;
                        bestMic = m; bestSpeaker = sp; bestPair = pair; bestPairReason = pairReason;
                    }
                    else if (total > secondTotal) secondTotal = total;
                }
            result.Mic = bestMic.Device;
            result.Speaker = bestSpeaker.Device;
            result.PairBonus = bestPair;
            result.PairReason = bestPairReason;
            result.Margin = secondTotal == int.MinValue ? int.MaxValue : bestTotal - secondTotal;
            result.UsedSavedMic = IsSavedDevice(result.Mic, savedMicName, savedMicHardwareId);
            result.UsedSavedSpeaker = IsSavedDevice(result.Speaker, savedSpeakerName, savedSpeakerHardwareId);

            bool micAmbiguous = result.MicCandidates.Count > 1 && !result.UsedSavedMic &&
                result.MicCandidates[0].Score - result.MicCandidates[1].Score <= 35;
            bool speakerAmbiguous = result.SpeakerCandidates.Count > 1 && !result.UsedSavedSpeaker &&
                result.SpeakerCandidates[0].Score - result.SpeakerCandidates[1].Score <= 35 &&
                !IsDisplaySpeaker(result.SpeakerCandidates[1].Device.Name);
            // 耳麦成对或系统默认形成明显领先时，组合分差说了算，不因单项接近误停。
            if (result.Margin > 60) { micAmbiguous = false; speakerAmbiguous = false; }
            if (result.Margin <= 35 || micAmbiguous || speakerAmbiguous)
            {
                result.NeedsConfirmation = true;
                var parts = new List<string>();
                if (micAmbiguous || result.Margin <= 35) parts.Add("麦克风有几台评分接近");
                if (speakerAmbiguous || result.Margin <= 35) parts.Add("耳机/音箱有几台评分接近");
                result.ConfirmationReason = string.Join("，", parts.ToArray());
            }
            return result;
        }
        public static string DescribeCandidates(string label, List<ScoredDevice> candidates, DeviceInfo selected)
        {
            if (candidates == null || candidates.Count == 0) return label + "候选：无";
            var parts = new List<string>();
            int shown = Math.Min(4, candidates.Count);
            for (int i = 0; i < shown; i++)
            {
                ScoredDevice c = candidates[i];
                parts.Add((selected != null && c.Device == selected ? "已选 " : "") + c.Device.Name +
                          "（" + c.Score + "分：" + c.ReasonText + "）");
            }
            if (candidates.Count > shown) parts.Add("另有 " + (candidates.Count - shown) + " 台");
            return label + "候选：" + string.Join("；", parts.ToArray());
        }
        // 一键配置自动选麦克风：优先系统默认/麦克风阵列，候选已排除虚拟设备
        public static DeviceInfo AutoSelectMic(List<DeviceInfo> candidates, string systemDefaultName)
        {
            var scored = ScoreAll(candidates, true, systemDefaultName, "", "", null);
            return scored.Count > 0 ? scored[0].Device : null;
        }
        // 一键配置自动选耳机：优先耳机类，排除显示器/HDMI 音箱与虚拟设备；只有显示器音箱时才退而选它（调用方警告）
        public static DeviceInfo AutoSelectSpeaker(List<DeviceInfo> candidates, string systemDefaultName)
        {
            var scored = ScoreAll(candidates, false, systemDefaultName, "", "", null);
            return scored.Count > 0 ? scored[0].Device : null;
        }

        // ---- v2.1 A1 自动修复改选：只从当前已连接的真实输出里按现有评分选 ----
        public class SpeakerPick
        {
            public DeviceInfo Device;                 // 选中的（拿不准时也给出，供提示确认）
            public List<ScoredDevice> Candidates = new List<ScoredDevice>();
            public bool NeedsConfirmation;            // 评分接近/只剩显示器音箱：不硬选，等用户确认
            public string ConfirmationReason = "";
        }
        // 蓝牙耳机判定（名字/HardwareId 特征）：蓝牙耳机采样率（HFP 16k/44.1k 与引擎 48k 不合）、
        // 被其他软件独占、断连都会让 A1 打不开（真机：JLab GO Pop+ 48kHz 报错），修复时降分/黑名单。
        public static bool IsBluetoothLike(string name, string hardwareId)
        {
            string n = ((name ?? "") + " " + (hardwareId ?? "")).ToLowerInvariant();
            string[] keys = { "bluetooth", "蓝牙", "hands-free", "hands free", "airpods", "buds",
                "earbuds", "jlab", "freebuds", "bthenum", "a2dp", "hfp" };
            foreach (string k in keys) if (n.Contains(k)) return true;
            return false;
        }
        // outputs=Voicemeeter 输出枚举；activeNames=Windows 已连接输出端点名（为空表示没拿到名单，
        // 此时退而以 Voicemeeter 枚举为准，不误判全部断开）。已断开的保存设备直接排除，
        // 不会因为「以前确认过」的高分被重新选回一台不在场的耳机。
        // excludedNames=本次运行失效黑名单（绝不再选）；preferWired=A1 修复时蓝牙降分、有线优先。
        public static SpeakerPick PickConnectedSpeaker(List<DeviceInfo> outputs,
            string systemDefaultName, string savedName, string savedHardwareId, List<string> activeNames,
            List<string> excludedNames, bool preferWired)
        {
            var pick = new SpeakerPick();
            var real = RealCandidates(outputs ?? new List<DeviceInfo>());
            var connected = new List<DeviceInfo>();
            foreach (DeviceInfo d in real)
            {
                if (excludedNames != null && NameInList(d.Name, excludedNames)) continue;
                if (activeNames == null || activeNames.Count == 0 || IsActiveEndpoint(d, activeNames))
                    connected.Add(d);
            }
            pick.Candidates = ScoreAll(connected, false, systemDefaultName, savedName, savedHardwareId, activeNames);
            if (preferWired)
            {
                foreach (ScoredDevice c in pick.Candidates)
                    if (IsBluetoothLike(c.Device.Name, c.Device.HardwareId) &&
                        !IsSavedDevice(c.Device, savedName, savedHardwareId))
                    { c.Score -= 60; c.Reasons.Add("蓝牙耳机，A1 修复优先有线，降分"); }
                pick.Candidates.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score)
                    : string.Compare(a.Device.Name, b.Device.Name, StringComparison.OrdinalIgnoreCase));
            }
            if (pick.Candidates.Count == 0) return pick;
            pick.Device = pick.Candidates[0].Device;
            if (IsDisplaySpeaker(pick.Device.Name))
            {
                // 只剩显示器音箱：外放会回环，绝不自动切过去，等用户连耳机/确认
                pick.NeedsConfirmation = true;
                pick.ConfirmationReason = "只检测到显示器音箱 " + pick.Device.Name + "，请先连上耳机";
                return pick;
            }
            bool usedSaved = IsSavedDevice(pick.Device, savedName, savedHardwareId);
            if (!usedSaved && pick.Candidates.Count > 1 &&
                !IsDisplaySpeaker(pick.Candidates[1].Device.Name) &&
                pick.Candidates[0].Score - pick.Candidates[1].Score <= 35)
            {
                pick.NeedsConfirmation = true;
                pick.ConfirmationReason = "有几台耳机/音箱评分接近（" + pick.Candidates[0].Device.Name +
                    " / " + pick.Candidates[1].Device.Name + "），请点「设备设置」一键配置确认一次";
            }
            return pick;
        }
    }

    // Voicemeeter 虚拟设备判定：Remote API 枚举名与 Windows 显示名经常不一致
    // （如 Voicemeeter VAIO / Voicemeeter AUX VAIO / 带 (VB-Audio Voicemeeter VAIO) 后缀），
    // 按特征宽松判定四类，绝不能因为名字对不上就报「没装好」。
    public static class VirtualDevices
    {
        private static string N(string name) { return (name ?? "").ToLowerInvariant(); }
        private static bool IsVm(string name) { return N(name).Contains("voicemeeter"); }
        public static bool IsLine1(string name)
        {
            string n = N(name);
            return n.Contains("line 1") || n.Contains("virtual audio cable") || n.Contains("vb-audio virtual cable");
        }
        // 输出方向：Voicemeeter Input（VAIO 主路）
        public static bool IsVoicemeeterInput(string name)
        {
            string n = N(name);
            return IsVm(name) && !n.Contains("aux") && (n.Contains("input") || n.Contains("vaio"));
        }
        // 输出方向：Voicemeeter AUX Input
        public static bool IsVoicemeeterAux(string name)
        {
            string n = N(name);
            return IsVm(name) && n.Contains("aux") && !n.Contains("out b");
        }
        // 输入方向：Voicemeeter Out B1（也可能是 Voicemeeter VAIO 捕获端）
        public static bool IsOutB1(string name)
        {
            string n = N(name);
            if (!IsVm(name)) return false;
            if (n.Contains("b1")) return true;
            return !n.Contains("aux") && !n.Contains("b2") && (n.Contains("vaio") || n.Contains("out"));
        }
        // 输入方向：Voicemeeter Out B2（也可能是 Voicemeeter AUX VAIO 捕获端）
        public static bool IsOutB2(string name)
        {
            string n = N(name);
            if (!IsVm(name)) return false;
            if (n.Contains("b2")) return true;
            return n.Contains("aux") && !n.Contains("b1");
        }
        public class CheckResult
        {
            public bool Line1, Vin, Aux, B1, B2;
            public List<string> Missing = new List<string>();
            public bool AllOk { get { return Missing.Count == 0; } }
        }
        // 虚拟端点必须查 Windows CoreAudio 端点名单（播放+录音）：Remote API 的
        // Input/Output 枚举是给 Strip/Bus 选的硬件设备名单，里面没有 Voicemeeter
        // Input/AUX/Out B1/B2 这些虚拟端点，拿它查必然误报「没检测到」（v1.3 真机 bug）。
        public static CheckResult CheckEndpoints(List<string> captureNames, List<string> renderNames)
        {
            var r = new CheckResult();
            foreach (string name in captureNames ?? new List<string>())
            {
                if (IsLine1(name)) r.Line1 = true;
                if (IsOutB1(name)) r.B1 = true;
                if (IsOutB2(name)) r.B2 = true;
            }
            foreach (string name in renderNames ?? new List<string>())
            {
                if (IsLine1(name)) r.Line1 = true;
                if (IsVoicemeeterInput(name)) r.Vin = true;
                if (IsVoicemeeterAux(name)) r.Aux = true;
            }
            if (!r.Line1) r.Missing.Add("Line 1");
            if (!r.Vin) r.Missing.Add("Voicemeeter Input");
            if (!r.Aux) r.Missing.Add("Voicemeeter AUX Input");
            if (!r.B1) r.Missing.Add("Voicemeeter Out B1");
            if (!r.B2) r.Missing.Add("Voicemeeter Out B2");
            return r;
        }
        // 兼容旧调用：把设备名单转成名字列表走同一套判定（注意虚拟端点检测应传端点名单）
        public static CheckResult Check(List<DeviceInfo> inputs, List<DeviceInfo> outputs)
        {
            var capture = new List<string>();
            var render = new List<string>();
            foreach (DeviceInfo d in inputs ?? new List<DeviceInfo>()) capture.Add(d.Name);
            foreach (DeviceInfo d in outputs ?? new List<DeviceInfo>()) render.Add(d.Name);
            return CheckEndpoints(capture, render);
        }
        public static DeviceInfo FindLine1(List<DeviceInfo> inputs)
        {
            DeviceInfo best = null;
            foreach (DeviceInfo d in inputs)
                if (IsLine1(d.Name)) { if (d.Type == 3) return d; if (best == null) best = d; }
            return best;
        }

        // 虚拟线成对选择（v2.4 真机 bug）：电脑上可能同时有 VB-CABLE（CABLE Input/Output）
        // 和 Virtual Audio Cable（Line 1）两套线。SpeechTranslate Messenger输入（播放端）与
        // Voicemeeter Strip2 输入（录音端）必须同一套，否则英文 TTS 进不了 Voicemeeter。
        // 以 SpeechTranslate 实际能选的为准（v2.4 真机：其 Messenger输入下拉只有 Line 1
        // 和 Voicemod 线路，根本没有 CABLE Input，哪怕 Windows 里已启用）。所以优先 VAC
        // Line 1 两头配对，没有 VAC 完整一对时才退 VB-CABLE。
        public enum CableKind { None, VbCable, Vac }
        public static CableKind CableKindOf(string name)
        {
            string n = N(name);
            if (n.Contains("vb-audio virtual cable") || n.Contains("cable input") ||
                n.Contains("cable output") || n.Contains("cable in ")) return CableKind.VbCable;
            if (n.Contains("virtual audio cable") || n.Contains("line 1")) return CableKind.Vac;
            return CableKind.None;
        }
        public static bool PairConsistent(string renderName, string captureName)
        {
            CableKind a = CableKindOf(renderName), b = CableKindOf(captureName);
            return a != CableKind.None && a == b;
        }
        public class CablePair
        {
            public CableKind Kind = CableKind.None;
            public string RenderName = "";       // Messenger输入（播放端显示名）
            public DeviceInfo Capture;           // Strip2 输入（Remote API 设备）
            public bool Complete { get { return Kind != CableKind.None && RenderName != "" && Capture != null; } }
            public string Describe()
            {
                return (Kind == CableKind.VbCable ? "VB-CABLE" : Kind == CableKind.Vac ? "Virtual Audio Cable" : "虚拟线") +
                       "：" + RenderName + " ↔ " + (Capture != null ? Capture.Name : "（无录音端）");
            }
        }
        private static bool IsCableRenderSide(string name, CableKind kind)
        {
            string n = N(name);
            if (kind == CableKind.VbCable) return n.Contains("input") || n.Contains("cable in");
            return true; // VAC 播放端就是 Line 1
        }
        private static bool IsCableCaptureSide(string name, CableKind kind)
        {
            string n = N(name);
            if (kind == CableKind.VbCable) return n.Contains("output");
            return true;
        }
        // captureDevices: Voicemeeter Remote API 输入设备名单；renderNames: Windows 播放端点显示名
        public static CablePair ChoosePair(List<DeviceInfo> captureDevices, List<string> renderNames)
        {
            foreach (CableKind kind in new CableKind[] { CableKind.Vac, CableKind.VbCable })
            {
                string render = "";
                foreach (string name in renderNames ?? new List<string>())
                    if (CableKindOf(name) == kind && IsCableRenderSide(name, kind) && !IsVm(name))
                    { render = name; break; }
                DeviceInfo capture = null;
                foreach (DeviceInfo d in captureDevices ?? new List<DeviceInfo>())
                    if (CableKindOf(d.Name) == kind && IsCableCaptureSide(d.Name, kind))
                    { if (d.Type == 3) { capture = d; break; } if (capture == null) capture = d; }
                if (render != "" && capture != null)
                    return new CablePair { Kind = kind, RenderName = render, Capture = capture };
            }
            // 没有完整一对：退回旧行为（任一录音端），Complete=false 由调用方报告
            DeviceInfo any = FindLine1(captureDevices ?? new List<DeviceInfo>());
            if (any == null) return new CablePair();
            var pair = new CablePair { Kind = CableKindOf(any.Name), Capture = any };
            foreach (string name in renderNames ?? new List<string>())
                if (PairConsistent(name, any.Name) && IsCableRenderSide(name, pair.Kind)) { pair.RenderName = name; break; }
            return pair;
        }
        // 只看 Windows 端点名单选播放端（SpeechTranslate Messenger输入用），与 ChoosePair 同一优先序
        public static string ChooseRenderName(List<string> renderNames, List<string> captureNames)
        {
            foreach (CableKind kind in new CableKind[] { CableKind.Vac, CableKind.VbCable })
            {
                string render = "";
                foreach (string name in renderNames ?? new List<string>())
                    if (CableKindOf(name) == kind && IsCableRenderSide(name, kind) && !IsVm(name))
                    { render = name; break; }
                bool hasCapture = false;
                foreach (string name in captureNames ?? new List<string>())
                    if (CableKindOf(name) == kind && IsCableCaptureSide(name, kind)) { hasCapture = true; break; }
                if (render != "" && hasCapture) return render;
            }
            foreach (string name in renderNames ?? new List<string>())
                if (IsLine1(name) && !IsVm(name)) return name;
            return "";
        }
    }

    // 翻译软件固定为 SpeechTranslate：按进程名自动匹配，用户不用选
    public static class TranslatorProcess
    {
        public const string DefaultExe = "SpeechTranslate.exe";
        public static bool IsMatch(string processName)
        {
            if (string.IsNullOrEmpty(processName)) return false;
            string n = processName.ToLowerInvariant();
            if (n.EndsWith(".exe")) n = n.Substring(0, n.Length - 4);
            return n.Contains("speechtranslate");
        }
        // 返回正在运行的 SpeechTranslate 进程 exe 名，没运行返回 null
        public static string FindRunningExeName()
        {
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try { if (IsMatch(p.ProcessName)) return p.ProcessName + ".exe"; }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch (Exception ex) { Log.Write("查找 SpeechTranslate 进程失败: " + ex.Message); }
            return null;
        }
    }

    public static class ModeLogic
    {
        public static string ModeName(VoiceMode m)
        {
            return m == VoiceMode.Translate ? "翻译模式" : "正常模式"; // Share 为旧配置兼容，界面只剩双模式
        }
        // 生成要写入 Voicemeeter 的全部浮点参数。Strip: 0麦 1变声 2英语 3网页 4对方; Bus: 0=A1 1=A2 2=A3 3=B1 4=B2
        public static Dictionary<string, float> BuildParameters(VoiceMode mode, Controls c)
        {
            var p = new Dictionary<string, float>();
            Action<string, double> set = (k, v) => p[k] = (float)v;
            for (int i = 0; i < 5; i++)
            {
                set("Strip[" + i + "].Mono", 0);
                set("Strip[" + i + "].Solo", 0);
                set("Strip[" + i + "].MC", 0);
                set("Strip[" + i + "].Karaoke", 0);
                set("Strip[" + i + "].A2", 0);
                set("Strip[" + i + "].A3", 0);
            }
            for (int b = 0; b < 5; b++)
            {
                set("Bus[" + b + "].Mute", 0);
                set("Bus[" + b + "].Gain", 0);
                set("Bus[" + b + "].Mono", 0);
            }
            // Strip1 变声麦永远静音备用
            set("Strip[1].Mute", 1); set("Strip[1].A1", 0); set("Strip[1].B1", 0); set("Strip[1].B2", 0); set("Strip[1].Gain", 0);
            // 网页 Strip3：A1 自己听，B1 按开关给对方
            set("Strip[3].Mute", 0); set("Strip[3].A1", 1); set("Strip[3].B1", c.WebOn ? 1 : 0); set("Strip[3].B2", 0);
            set("Strip[3].Gain", c.WebGain);
            // 对方 Strip4：开关/音量直接绑 Mute/Gain（老师意见），路由按模式
            set("Strip[4].Mute", c.OtherOn ? 0 : 1);
            set("Strip[4].Gain", c.OtherGain);
            set("Strip[4].B1", 0);
            if (mode == VoiceMode.Translate)
            {
                set("Strip[0].Mute", 1); set("Strip[0].A1", 0); set("Strip[0].B1", 0); set("Strip[0].B2", 0);
                set("Strip[0].Gain", c.MyGain);
                set("Strip[2].Mute", c.MyOn ? 0 : 1);
                set("Strip[2].A1", c.MonitorEnglish ? 1 : 0);
                set("Strip[2].B1", 1); set("Strip[2].B2", 0);
                set("Strip[2].Gain", c.MyGain);
                set("Strip[4].A1", 0); set("Strip[4].B2", 1);
            }
            else
            {
                set("Strip[0].Mute", c.MyOn ? 0 : 1);
                set("Strip[0].A1", 0); set("Strip[0].B1", 1); set("Strip[0].B2", 0);
                set("Strip[0].Gain", c.MyGain);
                set("Strip[2].Mute", 1); set("Strip[2].A1", 0); set("Strip[2].B1", 0); set("Strip[2].B2", 0);
                set("Strip[2].Gain", c.MyGain);
                set("Strip[4].A1", 1); set("Strip[4].B2", 0);
            }
            return p;
        }
        public static string Describe(VoiceMode mode, Controls c)
        {
            if (mode == VoiceMode.Translate)
                return "对方只听合成英语" + (c.WebOn ? "，网页声也正在发给对方" : "") + "；你听中文译文";
            return "对方听你原声，你听对方原声" + (c.WebOn ? "，网页声也正在发给对方（共享）" : "，网页声只给你自己");
        }
    }

    // 按软件自动指派音频设备（用户定版用法）：
    // 翻译时用桌面 WhatsApp + 网页 WhatsApp(Chrome)，共享不用翻译、可能用 WhatsApp 或别的软件，两者独立。
    // 桌面 WhatsApp / Microsoft Teams：输出恒指 AUX（对方声音进 Strip4），输入恒指 Out B1，两个模式都一样。
    // Teams 内部设备名与 Windows 不一致（Out 7/Out 6、两个同名扬声器），靠按应用指派端点 ID 精确区分，不靠显示名。
    // Chrome/Edge：翻译模式输出指 AUX（网页版 WhatsApp 对方声音进 Strip4→B2→翻译软件）；
    //             正常/共享输出指 Voicemeeter Input（网页声音走 Strip3，共享时 B1 发给对方）；输入恒指 Out B1。
    // 注意：同浏览器里通话和网页声没法分开，共享网页声音给 WhatsApp 对方时用桌面 WhatsApp 通话 + Chrome 放网页。
    public static class AppAudioRouting
    {
        public enum AppKind { Other = 0, WhatsAppDesktop = 1, Browser = 2, Teams = 3 }
        public enum EndpointTarget { Aux = 0, VoicemeeterInput = 1, OutB1 = 2 }

        public static AppKind ClassifyProcess(string processName)
        {
            if (string.IsNullOrEmpty(processName)) return AppKind.Other;
            string n = processName.ToLowerInvariant();
            if (n.EndsWith(".exe")) n = n.Substring(0, n.Length - 4);
            if (n == "chrome" || n == "msedge") return AppKind.Browser;
            if (n == "ms-teams" || n == "teams") return AppKind.Teams; // 新版 ms-teams.exe / 旧版 Teams.exe
            if (n.StartsWith("whatsapp")) return AppKind.WhatsAppDesktop; // WhatsApp / WhatsApp.Root / WhatsAppBeta 等变体
            return AppKind.Other;
        }
        public static EndpointTarget WhatsAppOutputTarget(VoiceMode mode) { return EndpointTarget.Aux; }
        public static EndpointTarget TeamsOutputTarget(VoiceMode mode) { return EndpointTarget.Aux; }
        public static EndpointTarget BrowserOutputTarget(VoiceMode mode)
        {
            return mode == VoiceMode.Translate ? EndpointTarget.Aux : EndpointTarget.VoicemeeterInput;
        }
        public static EndpointTarget InputTarget(VoiceMode mode) { return EndpointTarget.OutB1; }
        public static string TargetName(EndpointTarget t)
        {
            return t == EndpointTarget.Aux ? "Voicemeeter AUX Input"
                 : t == EndpointTarget.VoicemeeterInput ? "Voicemeeter Input" : "Voicemeeter Out B1";
        }
        // 端点名匹配：与 VirtualDevices 同一套宽松判定（VAIO 变体名也认）
        public static bool EndpointMatchesTarget(string friendlyName, EndpointTarget t)
        {
            if (t == EndpointTarget.Aux) return VirtualDevices.IsVoicemeeterAux(friendlyName);
            if (t == EndpointTarget.VoicemeeterInput) return VirtualDevices.IsVoicemeeterInput(friendlyName);
            return VirtualDevices.IsOutB1(friendlyName);
        }

        // 四个要常驻监测的应用组：桌面 WhatsApp / Chrome / Edge / Teams 分开汇报、分开指派
        public enum AppGroup { WhatsAppDesktop = 0, Chrome = 1, Edge = 2, Teams = 3 }
        public static readonly AppGroup[] AllGroups = new AppGroup[]
            { AppGroup.WhatsAppDesktop, AppGroup.Chrome, AppGroup.Edge, AppGroup.Teams };
        public static bool GroupOfProcess(string processName, out AppGroup group)
        {
            group = AppGroup.Chrome;
            if (string.IsNullOrEmpty(processName)) return false;
            string n = processName.ToLowerInvariant();
            if (n.EndsWith(".exe")) n = n.Substring(0, n.Length - 4);
            if (n == "chrome") { group = AppGroup.Chrome; return true; }
            if (n == "msedge") { group = AppGroup.Edge; return true; }
            if (n.StartsWith("whatsapp")) { group = AppGroup.WhatsAppDesktop; return true; }
            if (n == "ms-teams" || n == "teams") { group = AppGroup.Teams; return true; }
            return false;
        }
        public static string GroupLabel(AppGroup g)
        {
            return g == AppGroup.WhatsAppDesktop ? "桌面 WhatsApp"
                 : g == AppGroup.Chrome ? "Chrome 网页版"
                 : g == AppGroup.Edge ? "Edge 网页版" : "Microsoft Teams";
        }
        public static EndpointTarget OutputTarget(AppGroup g, VoiceMode mode)
        {
            return g == AppGroup.WhatsAppDesktop ? WhatsAppOutputTarget(mode)
                 : g == AppGroup.Teams ? TeamsOutputTarget(mode) : BrowserOutputTarget(mode);
        }

        public class Result
        {
            public List<string> Lines = new List<string>();
            public string ShortNote = "";
            public bool AnyFailure = false;
            public bool AnyNotRunning = false;
        }

        // ---- 常驻监测状态机（纯逻辑，可 mock 测试）----
        // 每组状态：应用没打开 -> 已打开没音频会话 -> 指派成功 / 失败待重试。
        // 进程一出现先试指派一次（有的应用没会话也能设）；失败（多为 E_INVALIDARG 没会话）
        // 等音频会话出现立刻重试，会话一直不出现也每隔几轮重试；成功后不再反复调用，
        // 模式切换或新进程出现才重新指派。
        public enum AssignState { WaitingApp = 0, WaitingSession = 1, Assigned = 2, FailedRetry = 3 }
        public class AssignOutcome
        {
            public bool Ok;
            public bool Verified;   // 读回 GetPersisted 与目标一致
            public string Reason = "";
            public AssignOutcome(bool ok, bool verified, string reason)
            { Ok = ok; Verified = verified; Reason = reason ?? ""; }
        }
        public delegate AssignOutcome AssignFunc(AppGroup group, int pid, VoiceMode mode);
        public class GroupState
        {
            public AppGroup Group;
            public AssignState State;
            public int PidCount;
            public bool Verified;
            public string Detail = "";
            public string Signature()
            { return (int)Group + ":" + (int)State + ":" + Verified + ":" + Detail; }
        }
        public class TickResult
        {
            public List<GroupState> Groups = new List<GroupState>();
            public List<string> Events = new List<string>(); // 本轮新发生的（指派成功/失败），给状态条
            public bool Changed = false;
            public GroupState Of(AppGroup g)
            {
                foreach (var s in Groups) if (s.Group == g) return s;
                return null;
            }
        }

        public class AppMonitor
        {
            public const int RetryEveryTicks = 4; // 失败后无会话时每 4 轮重试（轮询约 2.5 秒一轮）
            private readonly Dictionary<int, string> assignedKeyByPid = new Dictionary<int, string>();
            private readonly Dictionary<int, bool> verifiedByPid = new Dictionary<int, bool>();
            private readonly Dictionary<int, int> lastAttemptTickByPid = new Dictionary<int, int>();
            private readonly Dictionary<int, string> lastFailReasonByPid = new Dictionary<int, string>();
            private int tickCount = 0;
            private string lastSignature = "";

            private static string Key(AppGroup g, VoiceMode mode) { return (int)g + "@" + (int)mode; }
            public bool IsAssigned(AppGroup g, int pid, VoiceMode mode)
            {
                string k;
                return assignedKeyByPid.TryGetValue(pid, out k) && k == Key(g, mode);
            }
            // 当前模式下是否还有已打开但没指派好的进程（决定要不要枚举音频会话）
            public bool NeedsSessionCheck(VoiceMode mode, Dictionary<AppGroup, List<int>> pidsByGroup)
            {
                foreach (AppGroup g in AllGroups)
                {
                    List<int> pids;
                    if (!pidsByGroup.TryGetValue(g, out pids)) continue;
                    foreach (int pid in pids) if (!IsAssigned(g, pid, mode)) return true;
                }
                return false;
            }
            public TickResult Tick(VoiceMode mode, Dictionary<AppGroup, List<int>> pidsByGroup,
                HashSet<int> sessionPids, AssignFunc assign)
            {
                tickCount++;
                if (sessionPids == null) sessionPids = new HashSet<int>();
                var result = new TickResult();
                var alive = new HashSet<int>();
                foreach (AppGroup g in AllGroups)
                {
                    List<int> pids;
                    if (!pidsByGroup.TryGetValue(g, out pids) || pids == null) pids = new List<int>();
                    foreach (int pid in pids) alive.Add(pid);
                    var state = new GroupState { Group = g, PidCount = pids.Count };
                    if (pids.Count == 0)
                    {
                        state.State = AssignState.WaitingApp;
                        state.Detail = "应用没打开，打开后自动配置";
                        result.Groups.Add(state);
                        continue;
                    }
                    // Chrome/Edge 是多进程：只有真正出声的那个进程有音频会话，
                    // 其余辅助进程指派必然 E_INVALIDARG。优先指派有会话的进程，
                    // 组内一个成功就算整组配好（持久指派按应用生效），不要求每个进程都成功。
                    // 没会话时只试一个代表进程（最小 pid，多为主进程），会话出现立刻再指派。
                    var ordered = new List<int>(pids);
                    ordered.Sort((a, b) =>
                    {
                        bool sa = sessionPids.Contains(a), sb = sessionPids.Contains(b);
                        if (sa != sb) return sa ? -1 : 1;
                        return a.CompareTo(b);
                    });
                    bool anySession = false;
                    foreach (int pid in pids) if (sessionPids.Contains(pid)) anySession = true;
                    int assigned = 0; bool allVerified = true; bool sessionAssigned = false;
                    string failReason = "";
                    bool triedRepresentative = false;
                    foreach (int pid in ordered)
                    {
                        if (sessionAssigned) break; // 组内已有会话进程配好，不再碰辅助进程
                        bool hasSession = sessionPids.Contains(pid);
                        if (IsAssigned(g, pid, mode))
                        {
                            assigned++;
                            if (hasSession) sessionAssigned = true;
                            bool v; if (!verifiedByPid.TryGetValue(pid, out v) || !v) allVerified = false;
                            continue;
                        }
                        if (anySession && !hasSession) continue; // 有会话进程时不指派辅助进程
                        if (!anySession && triedRepresentative) continue; // 没会话只试代表进程
                        int lastAttempt;
                        bool attemptedBefore = lastAttemptTickByPid.TryGetValue(pid, out lastAttempt);
                        bool shouldAttempt = !attemptedBefore
                            || hasSession
                            || tickCount - lastAttempt >= RetryEveryTicks;
                        if (!shouldAttempt)
                        {
                            string r;
                            if (lastFailReasonByPid.TryGetValue(pid, out r) && failReason.Length == 0) failReason = r;
                            triedRepresentative = true;
                            continue;
                        }
                        triedRepresentative = true;
                        lastAttemptTickByPid[pid] = tickCount;
                        AssignOutcome outcome;
                        try { outcome = assign(g, pid, mode); }
                        catch (Exception ex) { outcome = new AssignOutcome(false, false, "还没配好，正在自动重试"); Log.Write("指派异常 " + GroupLabel(g) + " pid=" + pid + ": " + ex.Message); }
                        if (outcome != null && outcome.Ok)
                        {
                            assignedKeyByPid[pid] = Key(g, mode);
                            verifiedByPid[pid] = outcome.Verified;
                            lastFailReasonByPid.Remove(pid);
                            assigned++;
                            if (hasSession) sessionAssigned = true;
                            if (!outcome.Verified) allVerified = false;
                            result.Events.Add("✔ " + GroupLabel(g) + " 已自动配置好");
                        }
                        else
                        {
                            string reason = outcome != null && outcome.Reason.Length > 0 ? outcome.Reason : "还没配好，正在自动重试";
                            lastFailReasonByPid[pid] = reason;
                            if (failReason.Length == 0) failReason = reason;
                        }
                    }
                    if (sessionAssigned || (!anySession && assigned > 0))
                    {
                        state.State = AssignState.Assigned;
                        state.Verified = allVerified;
                        state.Detail = allVerified ? "已自动配置好" : "已自动配置好（已下发未验证）";
                    }
                    else if (!anySession)
                    {
                        state.State = AssignState.WaitingSession;
                        state.Detail = "已打开，开始播放或通话后会自动配置好，不用手动改";
                    }
                    else
                    {
                        state.State = AssignState.FailedRetry;
                        state.Detail = "正在自动重试，开始通话后会自动配置好，不用手动改";
                        result.Events.Add("⚠ " + GroupLabel(g) + " 正在自动重试，开始通话后会自动配置好");
                    }
                    result.Groups.Add(state);
                }
                // 清掉已退出进程的记录，下次打开重新指派
                var dead = new List<int>();
                foreach (int pid in assignedKeyByPid.Keys) if (!alive.Contains(pid)) dead.Add(pid);
                foreach (int pid in dead)
                {
                    assignedKeyByPid.Remove(pid); verifiedByPid.Remove(pid);
                    lastAttemptTickByPid.Remove(pid); lastFailReasonByPid.Remove(pid);
                }
                var sig = new StringBuilder();
                foreach (var s in result.Groups) sig.Append(s.Signature()).Append("|");
                result.Changed = sig.ToString() != lastSignature;
                lastSignature = sig.ToString();
                return result;
            }
        }

        // ---- 真机指派：解析端点 -> SetPersisted -> GetPersisted 读回验证 ----
        private static CoreAudio.Endpoint cachedAux, cachedVin, cachedB1;
        // 纯函数（可测）：按 MatchText（友好名+设备描述+接口名）解析三端点。
        // 同名端点（如 Teams 里两个「扬声器 VAIO」）靠描述里的 AUX 区分，最终指派按端点 Id 下发。
        public static bool ResolveFromLists(List<CoreAudio.Endpoint> render,
            List<CoreAudio.Endpoint> capture, out CoreAudio.Endpoint aux,
            out CoreAudio.Endpoint vin, out CoreAudio.Endpoint b1)
        {
            aux = vin = b1 = null;
            // v2.7：先按友好名精确匹配（Voicemeeter AUX Input / Voicemeeter Input / Out B1），
            // 精确名找不到才退宽松 MatchText；先到先得不被后来的同类端点覆盖，
            // 绝不把 AUX 解析成 Input（对方声音进错路、不进翻译软件）。
            foreach (var e in render ?? new List<CoreAudio.Endpoint>())
            {
                string f = (e.FriendlyName ?? "").ToLowerInvariant();
                if (aux == null && f.Contains("voicemeeter aux input")) aux = e;
                else if (vin == null && f.Contains("voicemeeter input") && !f.Contains("aux")) vin = e;
            }
            foreach (var e in capture ?? new List<CoreAudio.Endpoint>())
            {
                string f = (e.FriendlyName ?? "").ToLowerInvariant();
                if (b1 == null && f.Contains("voicemeeter out b1")) b1 = e;
            }
            foreach (var e in render ?? new List<CoreAudio.Endpoint>())
            {
                if (aux == null && EndpointMatchesTarget(e.MatchText, EndpointTarget.Aux)) aux = e;
                else if (vin == null && EndpointMatchesTarget(e.MatchText, EndpointTarget.VoicemeeterInput)) vin = e;
            }
            foreach (var e in capture ?? new List<CoreAudio.Endpoint>())
                if (b1 == null && EndpointMatchesTarget(e.MatchText, EndpointTarget.OutB1)) b1 = e;
            return aux != null && vin != null && b1 != null;
        }
        private static bool ResolveEndpoints(out CoreAudio.Endpoint aux,
            out CoreAudio.Endpoint vin, out CoreAudio.Endpoint b1, out string missing)
        {
            // v2.7：每次指派重新解析端点，不用缓存（设备禁用/重连后缓存会指错路）
            ResolveFromLists(CoreAudio.ListEndpoints(CoreAudio.ERender),
                CoreAudio.ListEndpoints(CoreAudio.ECapture),
                out cachedAux, out cachedVin, out cachedB1);
            aux = cachedAux; vin = cachedVin; b1 = cachedB1;
            missing = (aux == null ? "Voicemeeter AUX Input " : "") +
                      (vin == null ? "Voicemeeter Input " : "") +
                      (b1 == null ? "Voicemeeter Out B1" : "");
            if (missing.Trim().Length > 0) { cachedAux = cachedVin = cachedB1 = null; return false; }
            return true;
        }
        public static AssignOutcome AssignPid(AppGroup group, int pid, VoiceMode mode)
        {
            CoreAudio.Endpoint aux, vin, b1; string missing;
            if (!ResolveEndpoints(out aux, out vin, out b1, out missing))
            {
                Log.Write("按软件指派失败，缺端点: " + missing);
                return new AssignOutcome(false, false, "没找到 " + missing.Trim() + "，请确认 Banana 已安装");
            }
            CoreAudio.Endpoint output = OutputTarget(group, mode) == EndpointTarget.Aux ? aux : vin;
            string reason;
            Log.Write(GroupLabel(group) + " 指派尝试 pid=" + pid + " mode=" + mode +
                      " 输出端点=" + output.FriendlyName + " id=" + output.Id +
                      " 输入端点=" + b1.FriendlyName + " id=" + b1.Id);
            if (!CoreAudio.SetPersistedEndpoint(pid, CoreAudio.ERender, output.Id, out reason))
                return new AssignOutcome(false, false, reason);
            if (!CoreAudio.SetPersistedEndpoint(pid, CoreAudio.ECapture, b1.Id, out reason))
                return new AssignOutcome(false, false, reason);
            // 读回验证：输出/输入的 Console(0) 与 Communications(2) 角色都应等于目标端点
            bool verified = true;
            foreach (int role in new int[] { 0, 2 })
            {
                string gotOut = CoreAudio.GetPersistedEndpoint(pid, CoreAudio.ERender, role);
                string gotIn = CoreAudio.GetPersistedEndpoint(pid, CoreAudio.ECapture, role);
                if (!EndpointIdEquals(gotOut, output.Id) || !EndpointIdEquals(gotIn, b1.Id))
                {
                    verified = false;
                    Log.Write("指派读回不一致 pid=" + pid + " role=" + role +
                              " out=" + (gotOut ?? "null") + " 期望=" + output.Id +
                              " in=" + (gotIn ?? "null") + " 期望=" + b1.Id);
                }
            }
            Log.Write(GroupLabel(group) + " 指派 pid=" + pid + " mode=" + mode +
                      " out=" + output.FriendlyName + " in=" + b1.FriendlyName + " verified=" + verified);
            return new AssignOutcome(true, verified, "");
        }
        public static bool EndpointIdEquals(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        // 枚举当前四组应用进程（+ SpeechTranslate 是否运行，供常驻静音跟随）
        public static Dictionary<AppGroup, List<int>> CollectAppPids(out bool translatorRunning)
        {
            var map = new Dictionary<AppGroup, List<int>>();
            foreach (AppGroup g in AllGroups) map[g] = new List<int>();
            translatorRunning = false;
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        AppGroup g;
                        if (GroupOfProcess(p.ProcessName, out g) && !map[g].Contains(p.Id)) map[g].Add(p.Id);
                        else if (TranslatorProcess.IsMatch(p.ProcessName)) translatorRunning = true;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch (Exception ex) { Log.Write("枚举应用进程失败: " + ex.Message); }
            return map;
        }

        // 一键配置时的一次性指派+逐应用汇报。没打开/没会话不算失败：常驻监测会在打开/出声后自动配好，
        // 主流程不要求用户去音量合成器手动改（手动步骤只写日志兜底）。
        public static Result ApplyForMode(VoiceMode mode)
        {
            var r = new Result();
            bool translatorRunning;
            var pidsByGroup = CollectAppPids(out translatorRunning);
            var monitor = new AppMonitor();
            HashSet<int> sessionPids = monitor.NeedsSessionCheck(mode, pidsByGroup)
                ? CoreAudio.SessionProcessIds() : new HashSet<int>();
            TickResult tick = monitor.Tick(mode, pidsByGroup, sessionPids,
                (g, pid, m) => AssignPid(g, pid, m));
            var notes = new List<string>();
            foreach (GroupState s in tick.Groups)
            {
                string label = GroupLabel(s.Group);
                switch (s.State)
                {
                    case AssignState.Assigned:
                        r.Lines.Add("✔ " + label + " " + s.Detail);
                        break;
                    case AssignState.WaitingApp:
                        r.AnyNotRunning = true;
                        r.Lines.Add("⚠ " + label + " 没打开，打开后自动配置（不用手动改）");
                        notes.Add(label + "没打开，打开后自动配置");
                        break;
                    case AssignState.WaitingSession:
                        r.Lines.Add("⚠ " + label + " " + s.Detail);
                        notes.Add(label + "开始播放/通话后自动配置");
                        break;
                    default:
                        // 正在自动重试不算失败吓用户：黄字提醒，常驻监测会继续配
                        r.Lines.Add("⚠ " + label + " " + s.Detail);
                        notes.Add(label + "正在自动重试");
                        Log.Write(label + " 指派失败兜底（仅日志）: Windows 设置→系统→声音→音量合成器，" +
                                  label + " 输出选 " + TargetName(OutputTarget(s.Group, mode)) +
                                  "，输入选 Voicemeeter Out B1。原因=" + s.Detail);
                        break;
                }
            }
            if (notes.Count > 0) r.ShortNote = "（" + string.Join("；", notes.ToArray()) + "）";
            Log.Write("按软件指派 mode=" + mode + " failure=" + r.AnyFailure + " notRunning=" + r.AnyNotRunning);
            return r;
        }
    }
}

namespace VoiceModeSwitcher
{
    public interface IVoicemeeterClient : IDisposable
    {
        bool Available { get; }
        string LastError { get; }
        int VoicemeeterType { get; }   // 2=Banana
        bool Connect();
        List<DeviceInfo> InputDevices();
        List<DeviceInfo> OutputDevices();
        bool SetFloat(string name, float value);
        bool GetFloat(string name, out float value);
        bool SetString(string name, string value);
        bool GetString(string name, out string value);
        int IsDirty();
        float Strip4Level();           // 对方声音电平 dB，无信号约 -200
        bool RestartEngine();
        string DllPath { get; }
    }

    public class VoicemeeterClient : IVoicemeeterClient
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string path);
        [DllImport("VoicemeeterRemote64.dll")] private static extern int VBVMR_Login();
        [DllImport("VoicemeeterRemote64.dll")] private static extern int VBVMR_Logout();
        [DllImport("VoicemeeterRemote64.dll")] private static extern int VBVMR_RunVoicemeeter(int vType);
        [DllImport("VoicemeeterRemote64.dll")] private static extern int VBVMR_GetVoicemeeterType(out int pType);
        [DllImport("VoicemeeterRemote64.dll")] private static extern int VBVMR_IsParametersDirty();
        [DllImport("VoicemeeterRemote64.dll", CharSet = CharSet.Ansi)]
        private static extern int VBVMR_GetParameterFloat(string name, out float value);
        [DllImport("VoicemeeterRemote64.dll", CharSet = CharSet.Ansi)]
        private static extern int VBVMR_SetParameterFloat(string name, float value);
        // 官方 VoicemeeterRemote.h：参数名是 char*（ASCII），值是 unsigned short*（wchar_t），
        // 读回缓冲区 512 wchar。读回绝不能用 CharSet.Ansi 的 StringBuilder（按 ANSI 封送），
        // 那样 DLL 写入的 UTF-16 中文会被当 ANSI 读，必然乱码（v1.3 真机 bug）。
        [DllImport("VoicemeeterRemote64.dll", CharSet = CharSet.Ansi)]
        private static extern int VBVMR_SetParameterStringW(
            [MarshalAs(UnmanagedType.LPStr)] string name,
            [MarshalAs(UnmanagedType.LPWStr)] string value);
        [DllImport("VoicemeeterRemote64.dll", CharSet = CharSet.Ansi)]
        private static extern int VBVMR_GetParameterStringW(
            [MarshalAs(UnmanagedType.LPStr)] string name, byte[] value);
        [DllImport("VoicemeeterRemote64.dll")] private static extern int VBVMR_GetLevel(int nType, int nuChannel, out float value);
        [DllImport("VoicemeeterRemote64.dll")] private static extern int VBVMR_Input_GetDeviceNumber();
        [DllImport("VoicemeeterRemote64.dll")] private static extern int VBVMR_Output_GetDeviceNumber();
        [DllImport("VoicemeeterRemote64.dll", CharSet = CharSet.Unicode)]
        private static extern int VBVMR_Input_GetDeviceDescW(int index, out int type, StringBuilder name, StringBuilder hardwareId);
        [DllImport("VoicemeeterRemote64.dll", CharSet = CharSet.Unicode)]
        private static extern int VBVMR_Output_GetDeviceDescW(int index, out int type, StringBuilder name, StringBuilder hardwareId);

        public bool Available { get; private set; }
        public string LastError { get; private set; }
        public int VoicemeeterType { get; private set; }
        public string DllPath { get; private set; }
        private bool loggedIn;

        public static string FindDll()
        {
            var candidates = new List<string>();
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\VB:Voicemeeter {17359A74-1236-5467}"))
                {
                    if (key != null)
                    {
                        string uninstall = key.GetValue("UninstallString") as string;
                        if (!string.IsNullOrEmpty(uninstall))
                        {
                            string p = uninstall.Trim().Trim('"');
                            string dir = Path.GetDirectoryName(p);
                            if (!string.IsNullOrEmpty(dir)) candidates.Add(Path.Combine(dir, "VoicemeeterRemote64.dll"));
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Write("读注册表找 DLL 失败: " + ex.Message); }
            candidates.Add(@"C:\Program Files (x86)\VB\Voicemeeter\VoicemeeterRemote64.dll");
            candidates.Add(@"C:\Program Files\VB\Voicemeeter\VoicemeeterRemote64.dll");
            foreach (string c in candidates) if (File.Exists(c)) return c;
            return null;
        }

        public bool Connect()
        {
            LastError = "";
            try
            {
                DllPath = FindDll();
                if (DllPath == null)
                {
                    LastError = "没找到 Voicemeeter，请先安装 Voicemeeter Banana。";
                    Log.Write(LastError);
                    return false;
                }
                SetDllDirectory(Path.GetDirectoryName(DllPath));
                int r = VBVMR_Login();
                Log.Write("VBVMR_Login 返回 " + r + "，DLL=" + DllPath);
                if (r < 0) { LastError = "连接 Voicemeeter 失败（代码 " + r + "），请确认 Banana 已安装。"; return false; }
                loggedIn = true;
                if (r == 1)
                {
                    // 未启动：拉起 Banana 并等引擎就绪（老师意见：约 2 秒）
                    int rr = VBVMR_RunVoicemeeter(2);
                    Log.Write("VBVMR_RunVoicemeeter(2) 返回 " + rr);
                    if (rr < 0) { LastError = "Voicemeeter Banana 没装好，启动失败（代码 " + rr + "）。"; return false; }
                    Thread.Sleep(2000);
                }
                int type = 0;
                for (int i = 0; i < 20; i++)
                {
                    if (VBVMR_GetVoicemeeterType(out type) == 0 && type != 0) break;
                    Thread.Sleep(250);
                }
                VoicemeeterType = type;
                Log.Write("Voicemeeter 类型=" + type + "（2=Banana）");
                if (type == 0) { LastError = "Voicemeeter 没响应，请手动打开 Banana 后再试。"; return false; }
                if (type != 2)
                {
                    LastError = "当前运行的不是 Banana 版（类型 " + type + "），本软件需要 Banana，请打开 Banana 后重试。";
                    return false;
                }
                Available = true;
                return true;
            }
            catch (DllNotFoundException ex)
            {
                LastError = "加载 VoicemeeterRemote64.dll 失败：" + ex.Message;
                Log.Write(LastError);
                return false;
            }
            catch (Exception ex)
            {
                LastError = "连接 Voicemeeter 出错：" + ex.Message;
                Log.Write(LastError);
                return false;
            }
        }

        public List<DeviceInfo> InputDevices() { return Enumerate(true); }
        public List<DeviceInfo> OutputDevices() { return Enumerate(false); }
        private List<DeviceInfo> Enumerate(bool input)
        {
            var list = new List<DeviceInfo>();
            if (!Available) return list;
            try
            {
                int n = input ? VBVMR_Input_GetDeviceNumber() : VBVMR_Output_GetDeviceNumber();
                for (int i = 0; i < n; i++)
                {
                    int type; var name = new StringBuilder(512); var hid = new StringBuilder(512);
                    int r = input ? VBVMR_Input_GetDeviceDescW(i, out type, name, hid)
                                  : VBVMR_Output_GetDeviceDescW(i, out type, name, hid);
                    if (r != 0) continue;
                    list.Add(new DeviceInfo { Name = name.ToString(), HardwareId = hid.ToString(), Type = type, IsInput = input });
                }
            }
            catch (Exception ex) { Log.Write("枚举设备失败: " + ex.Message); }
            return list;
        }
        public bool SetFloat(string name, float value)
        {
            try { return VBVMR_SetParameterFloat(name, value) == 0; }
            catch (Exception ex) { Log.Write("SetFloat " + name + " 失败: " + ex.Message); return false; }
        }
        public bool GetFloat(string name, out float value)
        {
            value = 0;
            try { return VBVMR_GetParameterFloat(name, out value) == 0; }
            catch { return false; }
        }
        public bool SetString(string name, string value)
        {
            try { return VBVMR_SetParameterStringW(name, value) == 0; }
            catch (Exception ex) { Log.Write("SetString " + name + " 失败: " + ex.Message); return false; }
        }
        // 把 DLL 写回的 512 wchar 缓冲区按 UTF-16LE 解码（到双零终止符为止）
        public static string DecodeWideBuffer(byte[] buffer)
        {
            if (buffer == null || buffer.Length < 2) return "";
            int bytes = 0;
            while (bytes + 1 < buffer.Length && (buffer[bytes] != 0 || buffer[bytes + 1] != 0)) bytes += 2;
            return Encoding.Unicode.GetString(buffer, 0, bytes);
        }
        public bool GetString(string name, out string value)
        {
            value = "";
            try
            {
                var buffer = new byte[512 * 2]; // 官方头文件：512 wchar
                int r = VBVMR_GetParameterStringW(name, buffer);
                if (r != 0) { Log.Write("GetString " + name + " 返回 " + r); return false; }
                value = DecodeWideBuffer(buffer);
                return true;
            }
            catch (Exception ex) { Log.Write("GetString " + name + " 失败: " + ex.Message); return false; }
        }
        public int IsDirty()
        {
            try { return VBVMR_IsParametersDirty(); } catch { return -1; }
        }
        public float Strip4Level()
        {
            // Banana: Strip4(AUX) 前置推子电平通道 14/15（左右），取较大者
            float l, r;
            bool okl = false, okr = false;
            l = -200; r = -200;
            try { okl = VBVMR_GetLevel(0, 14, out l) == 0; } catch { }
            try { okr = VBVMR_GetLevel(0, 15, out r) == 0; } catch { }
            if (!okl && !okr) return -200;
            return Math.Max(okl ? l : -200, okr ? r : -200);
        }
        public bool RestartEngine() { return SetFloat("Command.Restart", 1f); }
        public void Dispose()
        {
            if (loggedIn) { try { VBVMR_Logout(); } catch { } loggedIn = false; }
            Available = false;
        }
    }

    // 自检用 mock：记录写入、读回一致
    public class MockVoicemeeterClient : IVoicemeeterClient
    {
        public Dictionary<string, float> Params = new Dictionary<string, float>();
        public Dictionary<string, string> Strings = new Dictionary<string, string>();
        // v2.1 A1 自测模拟：输出枚举覆盖、重启计数、Bus 写入失败、Bus 读回覆盖/前 N 次读回失败
        public List<DeviceInfo> OutputsOverride;
        public int RestartCount;
        public bool FailBusSet;
        public string BusReadbackOverride;
        public int FailBusReadCount;
        public bool Available { get { return true; } }
        public string LastError { get { return ""; } }
        public int VoicemeeterType { get { return 2; } }
        public string DllPath { get { return "(mock)"; } }
        public bool Connect() { return true; }
        public List<DeviceInfo> InputDevices()
        {
            return new List<DeviceInfo>
            {
                new DeviceInfo { Name = "麦克风阵列 (Intel)", HardwareId = "HID-MIC", Type = 3, IsInput = true },
                new DeviceInfo { Name = "Line 1 (Virtual Audio Cable)", HardwareId = "HID-LINE1", Type = 3, IsInput = true },
                new DeviceInfo { Name = "Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)", HardwareId = "HID-B1", Type = 3, IsInput = true },
                new DeviceInfo { Name = "Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)", HardwareId = "HID-B2", Type = 3, IsInput = true },
            };
        }
        public List<DeviceInfo> OutputDevices()
        {
            if (OutputsOverride != null) return OutputsOverride;
            return new List<DeviceInfo>
            {
                new DeviceInfo { Name = "耳机 (USB Audio)", HardwareId = "HID-HP", Type = 3, IsInput = false },
                new DeviceInfo { Name = "Voicemeeter Input (VB-Audio Voicemeeter VAIO)", HardwareId = "HID-VIN", Type = 3, IsInput = false },
                new DeviceInfo { Name = "Voicemeeter AUX Input (VB-Audio Voicemeeter VAIO)", HardwareId = "HID-AUX", Type = 3, IsInput = false },
                new DeviceInfo { Name = "Line 1 (Virtual Audio Cable)", HardwareId = "HID-LINE1-OUT", Type = 3, IsInput = false },
            };
        }
        public bool SetFloat(string name, float value) { Params[name] = value; return true; }
        public bool GetFloat(string name, out float value) { return Params.TryGetValue(name, out value); }
        public bool SetString(string name, string value)
        {
            if (FailBusSet && name == "Bus[0].Device.wdm") return false;
            Strings[name] = value;
            // 模拟官方语义：Device.wdm 只写，读回走只读的 Device.name
            if (name.EndsWith(".Device.wdm"))
                Strings[name.Substring(0, name.Length - ".Device.wdm".Length) + ".Device.name"] = value;
            return true;
        }
        public bool GetString(string name, out string value)
        {
            if (name.EndsWith(".Device.wdm")) { value = ""; return false; } // 只写参数读回为空
            if (name == "Bus[0].Device.name" && FailBusReadCount > 0)
            { FailBusReadCount--; value = ""; return false; } // 模拟 A1 打开失败读回报错
            if (name == "Bus[0].Device.name" && BusReadbackOverride != null)
            { value = BusReadbackOverride; return true; }
            return Strings.TryGetValue(name, out value);
        }
        public int IsDirty() { return 0; }
        public float Strip4Level() { return -200; }
        public bool RestartEngine() { Params["Command.Restart"] = 1; RestartCount++; return true; }
        public void Dispose() { }
    }

    public static class ModeApplier
    {
        // 批量写入 -> 等同步 -> 读回校验。返回失败项列表（空=全部成功）。
        public static List<string> Apply(IVoicemeeterClient vm, VoiceMode mode, Controls c)
        {
            var expected = ModeLogic.BuildParameters(mode, c);
            var failed = new List<string>();
            foreach (var kv in expected)
                if (!vm.SetFloat(kv.Key, kv.Value)) failed.Add(kv.Key + " 写入失败");
            Thread.Sleep(100);
            for (int i = 0; i < 20; i++)
            {
                int d = vm.IsDirty();
                if (d == 0) break;
                Thread.Sleep(50);
            }
            foreach (var kv in expected)
            {
                float actual;
                if (!vm.GetFloat(kv.Key, out actual)) { failed.Add(kv.Key + " 读回失败"); continue; }
                if (Math.Abs(actual - kv.Value) > 0.11f)
                    failed.Add(kv.Key + " 期望 " + kv.Value + " 实际 " + actual);
            }
            return failed;
        }
    }

    // ---- v2.1 A1 输出设备失效自动修复 ----
    // 真机故障：Voicemeeter 弹 Failed to Open Main Output Device (A1)（0x88890008），
    // 蓝牙耳机（如 JLab GO Pop+ 48kHz）采样率不合/被独占/断连最常见。普通用户不该去
    // Voicemeeter 里选 A1：本类在一键配置/切模式/常驻监测时检测失效，自动改选已连接
    // 有线耳机/音箱（现有评分、蓝牙降分、失效设备本次运行黑名单），重启引擎后读回验证。
    // 常驻监测节流：两次重启至少间隔 20 秒；修复失败指数退避 30 秒→5 分钟；
    // 同一失效状态只提示一次；已连接设备名单变化（插上耳机）才提前重试。
    public enum A1State { Healthy = 0, Empty = 1, Disconnected = 2, OpenFailed = 3, Unknown = 4 }
    public enum A1Action { None = 0, Repaired = 1, SwitchedBack = 2, NeedsUser = 3, Failed = 4, Throttled = 5 }
    public class A1Result
    {
        public A1State State;
        public A1Action Action;
        public string CurrentName = "";
        public DeviceInfo Candidate;
        public string Message = "";
        public bool ShouldNotify;
        public bool Verified;
    }
    public class A1OutputRepairer
    {
        public const int MinRestartIntervalSeconds = 20;
        private DateTime lastAttemptUtc = DateTime.MinValue;
        private DateTime nextAllowedUtc = DateTime.MinValue;
        private int failStreak;
        private string lastSignature = "";
        private string lastNotifiedKey = "";
        private string fallbackFrom = ""; // 原来保存的耳机（断开后临时改选，插回自动切回）
        private string fallbackTo = "";
        private readonly List<string> blacklist = new List<string>(); // 本次运行失效设备，绝不再自动选
        public List<string> Blacklist { get { return new List<string>(blacklist); } }
        public bool IsBlacklisted(string name) { return DeviceMatcher.NameInList(name, blacklist); }
        private void BlacklistAdd(string name)
        {
            if (string.IsNullOrEmpty(name) || IsBlacklisted(name)) return;
            blacklist.Add(name);
            Log.Write("A1 失效设备记入本次运行黑名单，不再自动选: " + name);
        }

        // 健康判定：为空 / 已断开（不在已连接输出端点名单）/ 打开失败
        // （读回报错、选到虚拟设备、或不在 Voicemeeter 输出枚举里）/ 名单都拿不到时 Unknown 不乱动。
        public static A1State Evaluate(bool readOk, string current,
            List<DeviceInfo> outputs, List<string> connectedNames, out string reason)
        {
            reason = "";
            if (!readOk) { reason = "A1 设备读回报错，打开失败"; return A1State.OpenFailed; }
            if (string.IsNullOrEmpty(current) || current.Trim().Length == 0)
            { reason = "A1 没有选输出设备"; return A1State.Empty; }
            if (DeviceMatcher.IsVirtual(current))
            { reason = "A1 选到了虚拟设备「" + current + "」"; return A1State.OpenFailed; }
            bool hasConnected = connectedNames != null && connectedNames.Count > 0;
            bool hasOutputs = outputs != null && outputs.Count > 0;
            if (!hasConnected && !hasOutputs) { reason = "拿不到已连接设备名单"; return A1State.Unknown; }
            if (hasConnected && !DeviceMatcher.NameInList(current, connectedNames))
            { reason = "「" + current + "」已断开，不在已连接输出里"; return A1State.Disconnected; }
            if (hasOutputs)
            {
                var realNames = new List<string>();
                foreach (DeviceInfo d in DeviceMatcher.RealCandidates(outputs)) realNames.Add(d.Name);
                if (!DeviceMatcher.NameInList(current, realNames))
                { reason = "Voicemeeter 打不开「" + current + "」（不在它的输出名单里，可能是采样率不合或被独占）"; return A1State.OpenFailed; }
            }
            return A1State.Healthy;
        }

        private bool TryApply(IVoicemeeterClient vm, DeviceInfo candidate, int waitMs,
            out bool verified, out string failReason)
        {
            verified = false; failReason = "";
            if (!vm.SetString("Bus[0].Device.wdm", candidate.Name))
            { failReason = "写入耳机设备失败"; return false; }
            if (!vm.RestartEngine())
            { failReason = "重启音频引擎失败"; return false; }
            if (waitMs > 0) Thread.Sleep(waitMs);
            string actual = "";
            for (int i = 0; i < 5; i++)
            {
                if (vm.GetString("Bus[0].Device.name", out actual) &&
                    DeviceMatcher.NamesMatch(actual, candidate.Name))
                { verified = true; return true; }
                if (waitMs > 0 && i < 4) Thread.Sleep(250);
            }
            failReason = string.IsNullOrEmpty(actual) ? "改选后读回为空" : "改选后读回是「" + actual + "」";
            return false;
        }

        private bool Throttled(bool force, DateTime nowUtc, string signature)
        {
            if (lastAttemptUtc != DateTime.MinValue &&
                (nowUtc - lastAttemptUtc).TotalSeconds < MinRestartIntervalSeconds) return true;
            if (!force && nowUtc < nextAllowedUtc && signature == lastSignature) return true;
            return false;
        }
        private int RegisterFailure(DateTime nowUtc)
        {
            failStreak++;
            int cooldown = Math.Min(300, 30 * (1 << Math.Min(4, failStreak - 1)));
            nextAllowedUtc = nowUtc.AddSeconds(cooldown);
            return cooldown;
        }
        private static string Signature(A1State state, string current, string candidate, List<string> connectedNames)
        {
            var names = connectedNames == null ? new List<string>() : new List<string>(connectedNames);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return (int)state + "|" + (current ?? "") + "|" + (candidate ?? "") + "|" + string.Join(",", names.ToArray());
        }
        private static DeviceInfo FindInOutputs(List<DeviceInfo> outputs, string name)
        {
            foreach (DeviceInfo d in DeviceMatcher.RealCandidates(outputs ?? new List<DeviceInfo>()))
                if (DeviceMatcher.NamesMatch(d.Name, name)) return d;
            return null;
        }

        // force=用户主动触发（一键配置/切模式/重置），可绕过失败退避但不绕过重启最小间隔。
        public A1Result Ensure(IVoicemeeterClient vm, List<DeviceInfo> outputs, List<string> connectedNames,
            Func<string> defaultNameProvider, string savedName, string savedHardwareId,
            bool force, DateTime nowUtc, int waitMs)
        {
            var result = new A1Result();
            string current;
            bool readOk = vm.GetString("Bus[0].Device.name", out current);
            if (!readOk) current = "";
            result.CurrentName = current ?? "";
            string reason;
            result.State = Evaluate(readOk, current, outputs, connectedNames, out reason);

            if (result.State == A1State.Unknown) { result.Action = A1Action.None; return result; }

            if (result.State == A1State.Healthy)
            {
                // 原耳机插回：临时改选期间记住的保存设备重新连接且不在黑名单，自动切回一次
                bool canSwitchBack = fallbackFrom.Length > 0 && fallbackTo.Length > 0 &&
                    DeviceMatcher.NamesMatch(savedName, fallbackFrom) &&
                    DeviceMatcher.NamesMatch(current, fallbackTo) &&
                    !DeviceMatcher.NamesMatch(current, fallbackFrom) &&
                    !IsBlacklisted(fallbackFrom) &&
                    (connectedNames == null || connectedNames.Count == 0 ||
                     DeviceMatcher.NameInList(fallbackFrom, connectedNames));
                DeviceInfo back = canSwitchBack ? FindInOutputs(outputs, fallbackFrom) : null;
                if (back != null)
                {
                    string sig = "switchback|" + fallbackFrom + "|" + fallbackTo;
                    if (Throttled(force, nowUtc, sig))
                    { result.Action = A1Action.Throttled; return result; }
                    lastAttemptUtc = nowUtc; lastSignature = sig;
                    bool verified; string failReason;
                    bool ok = TryApply(vm, back, waitMs, out verified, out failReason);
                    result.Candidate = back; result.Verified = verified;
                    if (ok)
                    {
                        failStreak = 0; fallbackFrom = ""; fallbackTo = "";
                        result.Action = A1Action.SwitchedBack; result.ShouldNotify = true;
                        result.Message = "✔ 原来的耳机「" + back.Name + "」已重新连接，已自动切回并重启音频引擎，读回确认成功。";
                        Log.Write("A1 自动切回原耳机 " + back.Name);
                    }
                    else
                    {
                        int cooldown = RegisterFailure(nowUtc);
                        result.Action = A1Action.Failed; result.ShouldNotify = true;
                        result.Message = "⚠ 原来的耳机「" + back.Name + "」已重新连接，但自动切回没成功（" + failReason +
                            "），软件会在 " + cooldown + " 秒后自动重试，也可以点「设备设置」一键配置。";
                        Log.Write("A1 切回原耳机失败: " + failReason);
                    }
                    return result;
                }
                if (fallbackTo.Length > 0 && !DeviceMatcher.NamesMatch(current, fallbackTo) &&
                    !DeviceMatcher.NamesMatch(current, fallbackFrom))
                { fallbackFrom = ""; fallbackTo = ""; } // 用户已手动改了 A1，不再惦记切回
                failStreak = 0; lastSignature = ""; lastNotifiedKey = "";
                result.Action = A1Action.None;
                return result;
            }

            // ---- A1 失效：失效的蓝牙/打不开的设备记黑名单，优先改选已连接有线耳机/音箱 ----
            // 读回报错时拿不到 A1 名字：按保存的耳机判断（A1 通常就是它），蓝牙则黑名单防反复选同一台；
            // A1 为空不算蓝牙失效，不黑名单（蓝牙-only 用户照常能被选上）。
            string failedName = !readOk ? (savedName ?? "") : current;
            DeviceInfo currentDevice = FindInOutputs(outputs, failedName);
            bool currentBluetooth = DeviceMatcher.IsBluetoothLike(failedName,
                currentDevice != null ? currentDevice.HardwareId : "");
            if (!string.IsNullOrEmpty(failedName) &&
                ((result.State == A1State.OpenFailed && !string.IsNullOrEmpty(current)) || currentBluetooth))
                BlacklistAdd(failedName);

            string defaultName = defaultNameProvider != null ? (defaultNameProvider() ?? "") : "";
            var pick = DeviceMatcher.PickConnectedSpeaker(outputs, defaultName, savedName, savedHardwareId,
                connectedNames, blacklist, true);
            string signature = Signature(result.State, failedName,
                pick.Device != null ? pick.Device.Name : "", connectedNames);
            result.Candidate = pick.Device;

            if (pick.Device == null || pick.NeedsConfirmation)
            {
                string head = currentBluetooth
                    ? "⚠ 蓝牙耳机「" + failedName + "」打不开（可能是采样率不合、被其他软件独占或已断连），本次运行内不再自动选它。"
                    : "⚠ 耳机输出失效（" + reason + "）。";
                string tail = pick.Device == null
                    ? "没找到已连接的有线耳机/音箱，请连上耳机，连好后软件会自动修复，不用去 Voicemeeter 里选 A1。"
                    : pick.ConfirmationReason + "，确认后软件会自动设好，不用去 Voicemeeter 里选 A1。";
                if (currentBluetooth && pick.Device != null)
                    tail += "想继续用这台蓝牙耳机，请重新连接它后点「设备设置」一键配置确认一次。";
                result.Action = A1Action.NeedsUser;
                result.Message = head + tail;
                result.ShouldNotify = signature != lastNotifiedKey;
                lastNotifiedKey = signature; lastSignature = signature;
                Log.Write("A1 失效待用户确认 state=" + result.State + " current=" + failedName +
                          " candidate=" + (pick.Device != null ? pick.Device.Name : "(无)"));
                return result;
            }

            if (Throttled(force, nowUtc, signature))
            { result.Action = A1Action.Throttled; return result; }

            lastAttemptUtc = nowUtc; lastSignature = signature;
            bool okVerified; string applyFail;
            bool applied = TryApply(vm, pick.Device, waitMs, out okVerified, out applyFail);
            result.Verified = okVerified;
            if (applied)
            {
                failStreak = 0;
                bool candidateIsSaved = DeviceMatcher.NamesMatch(pick.Device.Name, savedName);
                if (!candidateIsSaved && !string.IsNullOrEmpty(savedName) && !IsBlacklisted(savedName))
                { fallbackFrom = savedName; fallbackTo = pick.Device.Name; }
                else { fallbackFrom = ""; fallbackTo = ""; }
                result.Action = A1Action.Repaired; result.ShouldNotify = true;
                if (currentBluetooth && !DeviceMatcher.NamesMatch(failedName, pick.Device.Name))
                    result.Message = "✔ 蓝牙耳机「" + failedName + "」打不开（可能是采样率不合、被其他软件独占或已断连），" +
                        "已自动改选已连接的「" + pick.Device.Name + "」并重启音频引擎，读回确认成功。" +
                        "本次运行内不再自动选这台蓝牙耳机；想用它请重新连接后点「设备设置」一键配置确认。";
                else
                    result.Message = "✔ 耳机输出已自动修复：原来" +
                        (string.IsNullOrEmpty(current) ? "没选设备" : "「" + current + "」失效（" + reason + "）") +
                        "，已改选已连接的「" + pick.Device.Name + "」并重启音频引擎，读回确认成功，不用去 Voicemeeter 里选 A1。" +
                        (fallbackFrom.Length > 0 ? "原来的耳机插回后会自动切回。" : "");
                if (!DeviceMatcher.IsHeadphone(pick.Device.Name))
                    result.Message += "提醒：现在是音箱外放，最好戴耳机防回环。";
                lastNotifiedKey = signature + "|ok";
                Log.Write("A1 自动修复成功 " + failedName + " -> " + pick.Device.Name);
            }
            else
            {
                int cooldown = RegisterFailure(nowUtc);
                // 改选的蓝牙耳机也打不开：记黑名单，下次重试选下一台，不反复选同一台失效蓝牙；
                // 有线设备读回不对可能是瞬时问题，不黑名单，退避后重试同一台。
                if (DeviceMatcher.IsBluetoothLike(pick.Device.Name, pick.Device.HardwareId))
                    BlacklistAdd(pick.Device.Name);
                result.Action = A1Action.Failed; result.ShouldNotify = true;
                result.Message = "⚠ 耳机输出自动修复没成功（" + applyFail + "，已试改选「" + pick.Device.Name +
                    "」）。软件会在 " + cooldown + " 秒后自动重试；请确认耳机已连接、没被其他软件独占，" +
                    "也可以点「设备设置」一键配置。不用去 Voicemeeter 里选 A1。";
                Log.Write("A1 自动修复失败 candidate=" + pick.Device.Name + " reason=" + applyFail +
                          " cooldown=" + cooldown + "s");
            }
            return result;
        }
    }
}

namespace VoiceModeSwitcher
{
    // Windows CoreAudio 手写互操作：默认设备（IPolicyConfig）+ 按进程静音（IAudioSessionManager2）
    public static class CoreAudio
    {
        public const int ERender = 0, ECapture = 1;
        private const int DEVICE_STATE_ACTIVE = 0x1;
        private const int DEVICE_STATE_ALL = 0xF;

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            int GetDevice(string id, out IMMDevice device);
            int RegisterEndpointNotificationCallback(IntPtr client);
            int UnregisterEndpointNotificationCallback(IntPtr client);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            int GetCount(out uint count);
            int Item(uint index, out IMMDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            int OpenPropertyStore(int access, out IPropertyStore store);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetState(out int state);
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY { public Guid fmtid; public uint pid; }
        [StructLayout(LayoutKind.Explicit, Size = 16)]
        private struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public IntPtr pointerValue;
        }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            int GetCount(out uint count);
            int GetAt(uint index, out PROPERTYKEY key);
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
            int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
            int Commit();
        }
        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class PolicyConfigClient { }
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            int GetMixFormat(string deviceId, out IntPtr format);
            int GetDeviceFormat(string deviceId, int isDefault, out IntPtr format);
            int ResetDeviceFormat(string deviceId);
            int SetDeviceFormat(string deviceId, IntPtr endpointFormat, IntPtr mixFormat);
            int GetProcessingPeriod(string deviceId, int isDefault, out long defaultPeriod, out long minPeriod);
            int SetProcessingPeriod(string deviceId, ref long period);
            int GetShareMode(string deviceId, out IntPtr mode);
            int SetShareMode(string deviceId, IntPtr mode);
            int GetPropertyValue(string deviceId, int isFxStore, ref PROPERTYKEY key, out PROPVARIANT value);
            int SetPropertyValue(string deviceId, int isFxStore, ref PROPERTYKEY key, ref PROPVARIANT value);
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
            int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int isVisible);
        }
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            // IAudioSessionManager
            int GetAudioSessionControl(ref Guid sessionGuid, int streamFlags, out IntPtr control);
            int GetSimpleAudioVolume(ref Guid sessionGuid, int streamFlags, out IntPtr volume);
            // IAudioSessionManager2
            int GetSessionEnumerator(out IAudioSessionEnumerator enumerator);
            int RegisterSessionNotification(IntPtr notification);
            int UnregisterSessionNotification(IntPtr notification);
            int RegisterDuckNotification(string sessionId, IntPtr notification);
            int UnregisterDuckNotification(IntPtr notification);
        }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            int GetCount(out int count);
            int GetSession(int index, out IAudioSessionControl control);
        }
        [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl
        {
            int GetState(out int state);
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
            int GetGroupingParam(out Guid grouping);
            int SetGroupingParam(ref Guid grouping, ref Guid context);
            int RegisterAudioSessionNotification(IntPtr notification);
            int UnregisterAudioSessionNotification(IntPtr notification);
        }
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            int GetState(out int state);
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
            int GetGroupingParam(out Guid grouping);
            int SetGroupingParam(ref Guid grouping, ref Guid context);
            int RegisterAudioSessionNotification(IntPtr notification);
            int UnregisterAudioSessionNotification(IntPtr notification);
            int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetProcessId(out uint processId);
            int IsSystemSoundsSession();
            int SetDuckingPreference(int optOut);
        }
        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            int SetMasterVolume(float level, ref Guid context);
            int GetMasterVolume(out float level);
            int SetMute(int mute, ref Guid context);
            int GetMute(out int mute);
        }

        public class Endpoint
        {
            public string Id = "";
            public string FriendlyName = "";
            // 设备描述/接口名：同名端点靠它区分（如两个「扬声器 (VB-Audio Voicemeeter VAIO)」，
            // 描述分别是 Voicemeeter VAIO 与 Voicemeeter AUX VAIO），指派最终按 Id 精确下发。
            public string DeviceDesc = "";
            public string InterfaceName = "";
            public int Flow;
            public int State = 1; // DEVICE_STATE: 1启用 2禁用 4未呈现 8未插
            public string MatchText
            { get { return FriendlyName + " " + DeviceDesc + " " + InterfaceName; } }
        }

        private static IMMDeviceEnumerator Enumerator()
        {
            return (IMMDeviceEnumerator)new MMDeviceEnumerator();
        }
        private static string EndpointProperty(IMMDevice device, string fmtid, uint pid)
        {
            IPropertyStore store = null;
            try
            {
                if (device.OpenPropertyStore(0, out store) != 0) return "";
                var key = new PROPERTYKEY { fmtid = new Guid(fmtid), pid = pid };
                PROPVARIANT value;
                if (store.GetValue(ref key, out value) != 0) return "";
                if (value.vt == 31 && value.pointerValue != IntPtr.Zero) // VT_LPWSTR
                    return Marshal.PtrToStringUni(value.pointerValue) ?? "";
                return "";
            }
            catch { return ""; }
            finally { if (store != null) Marshal.ReleaseComObject(store); }
        }
        private static string FriendlyName(IMMDevice device)
        {
            // PKEY_Device_FriendlyName
            return EndpointProperty(device, "a45c254e-df1c-4efd-8020-67d146a850e0", 14);
        }
        public static List<Endpoint> ListEndpoints(int flow)
        { return ListEndpoints(flow, DEVICE_STATE_ACTIVE); }
        public static List<Endpoint> ListEndpointsAll(int flow)
        { return ListEndpoints(flow, DEVICE_STATE_ALL); }
        private static List<Endpoint> ListEndpoints(int flow, int stateMask)
        {
            var list = new List<Endpoint>();
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection col = null;
            try
            {
                enumerator = Enumerator();
                if (enumerator.EnumAudioEndpoints(flow, stateMask, out col) != 0) return list;
                uint count; col.GetCount(out count);
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        string id; int state = 1;
                        if (col.Item(i, out dev) != 0) continue;
                        dev.GetId(out id);
                        try { dev.GetState(out state); } catch { }
                        list.Add(new Endpoint
                        {
                            Id = id ?? "",
                            FriendlyName = FriendlyName(dev),
                            // PKEY_Device_DeviceDesc / PKEY_DeviceInterface_FriendlyName
                            DeviceDesc = EndpointProperty(dev, "a45c254e-df1c-4efd-8020-67d146a850e0", 2),
                            InterfaceName = EndpointProperty(dev, "026e516e-b814-414b-83cd-856d6fef4822", 2),
                            Flow = flow, State = state
                        });
                    }
                    finally { if (dev != null) Marshal.ReleaseComObject(dev); }
                }
            }
            catch (Exception ex) { Log.Write("枚举 Windows 端点失败: " + ex.Message); }
            finally
            {
                // 常驻监测每 2.5 秒枚举一次（A1 健康判定），COM 对象必须及时释放防长期泄漏
                if (col != null) Marshal.ReleaseComObject(col);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
            return list;
        }
        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeterInformation
        {
            int GetPeakValue(out float peak);
            int GetMeteringChannelCount(out uint count);
            int GetChannelsPeakValues(uint count, IntPtr peakValues);
            int QueryHardwareSupport(out uint support);
        }
        // 麦克风实测：读指定录音端点的峰值电平（0~1），读不到返回 -1。
        public static float MicPeak(string endpointFriendlyName)
        {
            try
            {
                IMMDeviceCollection col;
                if (Enumerator().EnumAudioEndpoints(ECapture, DEVICE_STATE_ACTIVE, out col) != 0) return -1;
                uint count; col.GetCount(out count);
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev;
                    if (col.Item(i, out dev) != 0) continue;
                    string name = FriendlyName(dev);
                    if (!DeviceMatcher.CoreName(name).Contains(DeviceMatcher.CoreName(endpointFriendlyName)) &&
                        !DeviceMatcher.CoreName(endpointFriendlyName).Contains(DeviceMatcher.CoreName(name)))
                        continue;
                    Guid iid = typeof(IAudioMeterInformation).GUID;
                    object obj;
                    if (dev.Activate(ref iid, 0x17, IntPtr.Zero, out obj) != 0) return -1;
                    float peak;
                    return ((IAudioMeterInformation)obj).GetPeakValue(out peak) == 0 ? peak : -1;
                }
            }
            catch (Exception ex) { Log.Write("读麦克风电平失败: " + ex.Message); }
            return -1;
        }
        // 耳机测试音：用 WinMM waveOut 按设备名选输出播放 880Hz 正弦音，找不到设备名用默认输出。
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WAVEOUTCAPS
        {
            public ushort wMid, wPid; public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public uint dwFormats; public ushort wChannels, wReserved1; public uint dwSupport;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec;
            public ushort nBlockAlign, wBitsPerSample, cbSize;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded;
            public IntPtr dwUser; public uint dwFlags, dwLoops;
            public IntPtr lpNext, reserved;
        }
        [DllImport("winmm.dll")] private static extern uint waveOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern int waveOutGetDevCaps(uint deviceId, out WAVEOUTCAPS caps, uint size);
        [DllImport("winmm.dll")]
        private static extern int waveOutOpen(out IntPtr handle, uint deviceId, ref WAVEFORMATEX format,
            IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr handle, ref WAVEHDR header, uint size);
        [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr handle, ref WAVEHDR header, uint size);
        [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr handle, ref WAVEHDR header, uint size);
        [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr handle);
        public static bool PlayTestTone(string speakerName, out string message)
        {
            message = "";
            try
            {
                uint deviceId = 0xFFFFFFFF; // WAVE_MAPPER 默认输出
                string core = DeviceMatcher.CoreName(speakerName);
                for (uint i = 0; i < waveOutGetNumDevs(); i++)
                {
                    WAVEOUTCAPS caps;
                    if (waveOutGetDevCaps(i, out caps, (uint)Marshal.SizeOf(typeof(WAVEOUTCAPS))) != 0) continue;
                    string capCore = DeviceMatcher.CoreName(caps.szPname ?? "");
                    if (capCore.Length >= 3 && (core.Contains(capCore) || capCore.Contains(core)))
                    { deviceId = i; break; }
                }
                const int sampleRate = 44100, seconds = 1;
                var format = new WAVEFORMATEX
                {
                    wFormatTag = 1, nChannels = 1, nSamplesPerSec = sampleRate,
                    nAvgBytesPerSec = sampleRate * 2, nBlockAlign = 2, wBitsPerSample = 16, cbSize = 0
                };
                IntPtr handle;
                if (waveOutOpen(out handle, deviceId, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0)
                { message = "测试音没放出来，请确认耳机已连接"; return false; }
                int samples = sampleRate * seconds;
                byte[] buffer = new byte[samples * 2];
                for (int i = 0; i < samples; i++)
                {
                    double t = (double)i / sampleRate;
                    double envelope = Math.Min(1.0, Math.Min(i, samples - i) / (sampleRate * 0.05));
                    short v = (short)(Math.Sin(2 * Math.PI * 880 * t) * 12000 * envelope);
                    buffer[i * 2] = (byte)(v & 0xFF); buffer[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
                }
                IntPtr data = Marshal.AllocHGlobal(buffer.Length);
                try
                {
                    Marshal.Copy(buffer, 0, data, buffer.Length);
                    var header = new WAVEHDR { lpData = data, dwBufferLength = (uint)buffer.Length };
                    uint headerSize = (uint)Marshal.SizeOf(typeof(WAVEHDR));
                    waveOutPrepareHeader(handle, ref header, headerSize);
                    waveOutWrite(handle, ref header, headerSize);
                    Thread.Sleep(1200);
                    waveOutUnprepareHeader(handle, ref header, headerSize);
                }
                finally { Marshal.FreeHGlobal(data); waveOutClose(handle); }
                message = deviceId == 0xFFFFFFFF
                    ? "已用系统默认输出播放测试音（没按名字找到这台耳机）"
                    : "已在选中的耳机/音箱播放测试音";
                return true;
            }
            catch (Exception ex)
            {
                message = "测试音没放出来：" + ex.Message;
                Log.Write("耳机测试音失败: " + ex);
                return false;
            }
        }
        public static Endpoint DefaultEndpoint(int flow)
        {
            try
            {
                IMMDevice dev; string id;
                if (Enumerator().GetDefaultAudioEndpoint(flow, 0, out dev) != 0) return null;
                dev.GetId(out id);
                return new Endpoint { Id = id ?? "", FriendlyName = FriendlyName(dev), Flow = flow };
            }
            catch (Exception ex) { Log.Write("取默认设备失败: " + ex.Message); return null; }
        }
        public static Endpoint FindVoicemeeterEndpoint(int flow, bool auxOrB1)
        {
            foreach (Endpoint e in ListEndpoints(flow))
            {
                bool hit = flow == ERender
                    ? (auxOrB1 ? VirtualDevices.IsVoicemeeterAux(e.FriendlyName) : VirtualDevices.IsVoicemeeterInput(e.FriendlyName))
                    : (auxOrB1 ? VirtualDevices.IsOutB2(e.FriendlyName) : VirtualDevices.IsOutB1(e.FriendlyName));
                if (hit) return e;
            }
            return null;
        }
        public static Endpoint FindEndpoint(int flow, string nameKeyword)
        {
            foreach (Endpoint e in ListEndpoints(flow))
                if (DeviceMatcher.NameContains(e.FriendlyName, nameKeyword)) return e;
            return null;
        }
        public static bool SetDefaultEndpoint(string deviceId)
        {
            try
            {
                var policy = (IPolicyConfig)new PolicyConfigClient();
                bool ok = true;
                for (int role = 0; role < 3; role++) // Console / Multimedia / Communications
                    if (policy.SetDefaultEndpoint(deviceId, role) != 0) ok = false;
                return ok;
            }
            catch (Exception ex) { Log.Write("设置默认设备失败: " + ex.Message); return false; }
        }

        // 启用/禁用端点（Windows 更多声音设置里右键禁用同款接口）。
        // 调用方必须先备份原状态；失败返回 false 并给出人话原因，绝不假报。
        public static bool SetEndpointVisibility(string deviceId, bool visible, out string reason)
        {
            reason = "";
            if (string.IsNullOrEmpty(deviceId)) { reason = "端点没找到"; return false; }
            try
            {
                var policy = (IPolicyConfig)new PolicyConfigClient();
                int hr = policy.SetEndpointVisibility(deviceId, visible ? 1 : 0);
                Log.Write("端点" + (visible ? "启用" : "禁用") + " id=" + deviceId +
                          " hr=0x" + hr.ToString("X8"));
                if (hr != 0) { reason = "系统没让改（可能需要管理员权限）"; return false; }
                return true;
            }
            catch (Exception ex)
            {
                reason = "系统没让改";
                Log.Write("SetEndpointVisibility 失败: " + ex.Message);
                return false;
            }
        }

        // 正在使用音频的进程（exe 名去重），排除本软件与 Voicemeeter
        public static List<string> AudioProcessNames()
        {
            var names = new List<string>();
            foreach (var s in AllSessions())
            {
                string n = ProcessName(s.ProcessId);
                if (n == null) continue;
                if (IsProtectedProcess(n)) continue;
                if (!names.Contains(n)) names.Add(n);
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }
        // 当前有音频会话的进程 ID 集合（常驻监测判断应用是否已开始播放/通话）
        public static HashSet<int> SessionProcessIds()
        {
            var set = new HashSet<int>();
            foreach (var s in AllSessions())
                if (s.ProcessId != 0) set.Add((int)s.ProcessId);
            return set;
        }
        public static bool IsProtectedProcess(string exeName)
        {
            if (string.IsNullOrEmpty(exeName)) return true;
            string n = exeName.ToLowerInvariant();
            string self = Process.GetCurrentProcess().ProcessName.ToLowerInvariant() + ".exe";
            return n == self || n.Contains("voicemeeter") || n == "audiodg.exe" || n == "svchost.exe" || n == "system";
        }
        private static string ProcessName(uint pid)
        {
            if (pid == 0) return null;
            try { return Process.GetProcessById((int)pid).ProcessName + ".exe"; }
            catch { return null; }
        }
        private class SessionInfo
        {
            public uint ProcessId;
            public ISimpleAudioVolume Volume;
        }
        private static List<SessionInfo> AllSessions()
        {
            var result = new List<SessionInfo>();
            foreach (int flow in new int[] { ERender, ECapture })
            {
                try
                {
                    IMMDeviceCollection col;
                    if (Enumerator().EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out col) != 0) continue;
                    uint count; col.GetCount(out count);
                    for (uint i = 0; i < count; i++)
                    {
                        IMMDevice dev;
                        if (col.Item(i, out dev) != 0) continue;
                        object mgrObj;
                        Guid iid = typeof(IAudioSessionManager2).GUID;
                        if (dev.Activate(ref iid, 0x17 /*CLSCTX_ALL*/, IntPtr.Zero, out mgrObj) != 0) continue;
                        var mgr = (IAudioSessionManager2)mgrObj;
                        IAudioSessionEnumerator sessions;
                        if (mgr.GetSessionEnumerator(out sessions) != 0) continue;
                        int scount; sessions.GetCount(out scount);
                        for (int j = 0; j < scount; j++)
                        {
                            IAudioSessionControl ctl;
                            if (sessions.GetSession(j, out ctl) != 0) continue;
                            var ctl2 = ctl as IAudioSessionControl2;
                            if (ctl2 == null) continue;
                            uint pid;
                            if (ctl2.GetProcessId(out pid) != 0) continue;
                            var vol = ctl as ISimpleAudioVolume;
                            result.Add(new SessionInfo { ProcessId = pid, Volume = vol });
                        }
                    }
                }
                catch (Exception ex) { Log.Write("枚举音频会话失败 flow=" + flow + ": " + ex.Message); }
            }
            return result;
        }
        // ---- 按应用指派默认端点（Windows 音量合成器同款未公开接口 IAudioPolicyConfigFactory，
        // EarTrumpet / SoundSwitch 同款做法）：AudioSes.dll 激活 Windows.Media.Internal.AudioPolicyConfig，
        // GetIids 取最后一个 IID 并与已知三个版本核对（Win10 16299 / Pre-H1H2 / H1H2+Win11），
        // vtable 25 槽 = SetPersistedDefaultAudioEndpoint，26 槽 = Get。deviceId 是 HSTRING。
        private static readonly string[] KnownAudioPolicyGuids = new string[]
        {
            "32aa8e18-6496-4e24-9f94-b800e7eccc45", // Windows 10.0.16299
            "2a59116d-6c4f-45e0-a74f-707e3fef9258", // Pre-H1H2
            "ab3d4648-e242-459f-b02f-541c70306324", // H1H2 / Win11
        };
        [DllImport("combase.dll", CharSet = CharSet.Unicode)]
        private static extern int WindowsCreateString(string sourceString, uint length, out IntPtr hstring);
        [DllImport("combase.dll")]
        private static extern int WindowsDeleteString(IntPtr hstring);
        [DllImport("combase.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);
        [DllImport("AudioSes.dll")]
        private static extern int DllGetActivationFactory(IntPtr activatableClassId, out IntPtr factory);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int QueryInterfaceDelegate(IntPtr self, IntPtr guid, ref IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetIidsDelegate(IntPtr self, out uint iidCount, out IntPtr iids);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetPersistedDelegate(IntPtr self, uint processId, int flow, int role, IntPtr deviceId);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetPersistedDelegate(IntPtr self, uint processId, int flow, int role, out IntPtr deviceId);

        private static IntPtr audioPolicyFactory = IntPtr.Zero;
        private static bool audioPolicyTried = false;
        public static string LastPolicyError = ""; // 指派接口不可用时的具体原因（状态条/日志用）
        private static IntPtr AudioPolicyFactory()
        {
            if (audioPolicyFactory != IntPtr.Zero) return audioPolicyFactory;
            if (audioPolicyTried) return IntPtr.Zero;
            audioPolicyTried = true;
            IntPtr classId = IntPtr.Zero, factory = IntPtr.Zero, iids = IntPtr.Zero;
            try
            {
                string className = "Windows.Media.Internal.AudioPolicyConfig";
                int hrCreate = WindowsCreateString(className, (uint)className.Length, out classId);
                if (hrCreate != 0)
                {
                    LastPolicyError = "这台电脑的系统接口暂时用不了，正在自动重试"; Log.Write("WindowsCreateString hr=0x" + hrCreate.ToString("X8"));
                    Log.Write("AudioPolicyConfig " + LastPolicyError);
                    return IntPtr.Zero;
                }
                int hr = DllGetActivationFactory(classId, out factory);
                if (hr != 0 || factory == IntPtr.Zero)
                {
                    LastPolicyError = "这台电脑的系统接口暂时用不了，正在自动重试";
                    Log.Write("AudioPolicyConfig 激活失败 hr=0x" + hr.ToString("X8"));
                    return IntPtr.Zero;
                }
                // IInspectable vtable: 0 QI, 1 AddRef, 2 Release, 3 GetIids, 4 GetRuntimeClassName, 5 GetTrustLevel
                IntPtr vtable = Marshal.ReadIntPtr(factory);
                var getIids = (GetIidsDelegate)Marshal.GetDelegateForFunctionPointer(
                    Marshal.ReadIntPtr(vtable, 3 * IntPtr.Size), typeof(GetIidsDelegate));
                uint count;
                hr = getIids(factory, out count, out iids);
                if (hr != 0 || count == 0 || iids == IntPtr.Zero)
                {
                    LastPolicyError = "这台电脑的系统接口暂时用不了，正在自动重试";
                    Log.Write("AudioPolicyConfig GetIids 失败 hr=0x" + hr.ToString("X8") + " count=" + count);
                    return IntPtr.Zero;
                }
                IntPtr lastIid = IntPtr.Add(iids, (int)(count - 1) * 16);
                var guidBytes = new byte[16];
                Marshal.Copy(lastIid, guidBytes, 0, 16);
                string iid = new Guid(guidBytes).ToString();
                bool known = false;
                foreach (string k in KnownAudioPolicyGuids)
                    if (string.Equals(k, iid, StringComparison.OrdinalIgnoreCase)) known = true;
                Log.Write("AudioPolicyConfig IID=" + iid + " known=" + known);
                if (!known)
                {
                    LastPolicyError = "这台电脑的系统接口暂时用不了，正在自动重试"; Log.Write("AudioPolicyConfig 版本不认识 IID=" + iid);
                    return IntPtr.Zero;
                }
                var queryInterface = (QueryInterfaceDelegate)Marshal.GetDelegateForFunctionPointer(
                    Marshal.ReadIntPtr(vtable, 0), typeof(QueryInterfaceDelegate));
                IntPtr result = IntPtr.Zero;
                hr = queryInterface(factory, lastIid, ref result);
                if (hr != 0 || result == IntPtr.Zero)
                {
                    LastPolicyError = "这台电脑的系统接口暂时用不了，正在自动重试";
                    Log.Write("AudioPolicyConfig QueryInterface 失败 hr=0x" + hr.ToString("X8"));
                    return IntPtr.Zero;
                }
                audioPolicyFactory = result;
                return audioPolicyFactory;
            }
            catch (Exception ex)
            {
                LastPolicyError = "这台电脑的系统接口暂时用不了，正在自动重试";
                Log.Write("AudioPolicyConfig 初始化失败: " + ex.Message);
                return IntPtr.Zero;
            }
            finally
            {
                if (classId != IntPtr.Zero) WindowsDeleteString(classId);
                if (iids != IntPtr.Zero) Marshal.FreeCoTaskMem(iids);
            }
        }
        // SetPersistedDefaultAudioEndpoint 要的不是 IMMDevice.GetId 的裸 ID
        // （{0.0.0.00000000}.{GUID}），而是包装过的设备接口路径：
        // \\?\SWD#MMDEVAPI#<裸ID>#<DEVINTERFACE GUID>。传裸 ID 系统直接 E_INVALIDARG，
        // 音量合成器里永远是「默认」（v1.6 真机根因，对照 SoundSwitch GenerateDeviceId）。
        private const string MmdevapiToken = @"\\?\SWD#MMDEVAPI#";
        private const string DevInterfaceRender = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
        private const string DevInterfaceCapture = "#{2eef81be-33fa-4800-9670-1cd474972c3f}";
        public static string WrapEndpointId(string deviceId, int flow)
        {
            if (string.IsNullOrEmpty(deviceId)) return deviceId;
            if (deviceId.StartsWith(MmdevapiToken, StringComparison.OrdinalIgnoreCase)) return deviceId;
            return MmdevapiToken + deviceId +
                (flow == ERender ? DevInterfaceRender : DevInterfaceCapture);
        }
        public static string UnwrapEndpointId(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return deviceId;
            string id = deviceId;
            if (id.StartsWith(MmdevapiToken, StringComparison.OrdinalIgnoreCase))
                id = id.Substring(MmdevapiToken.Length);
            if (id.EndsWith(DevInterfaceRender, StringComparison.OrdinalIgnoreCase))
                id = id.Substring(0, id.Length - DevInterfaceRender.Length);
            if (id.EndsWith(DevInterfaceCapture, StringComparison.OrdinalIgnoreCase))
                id = id.Substring(0, id.Length - DevInterfaceCapture.Length);
            return id;
        }
        // 把某进程的默认输出/输入端点指到指定设备（三个 role 都设，通话走 Communications）。
        // 进程没音频会话时系统返回 E_INVALIDARG，视为失败由调用方提示手动兜底。
        public static bool SetPersistedEndpoint(int processId, int flow, string deviceId)
        {
            string reason;
            return SetPersistedEndpoint(processId, flow, deviceId, out reason);
        }
        // 带失败原因：接口不可用 / 返回码（含 E_INVALIDARG 多为进程还没音频会话）分开报
        public static bool SetPersistedEndpoint(int processId, int flow, string deviceId, out string reason)
        {
            reason = "";
            if (processId <= 0) { reason = "进程未运行"; return false; }
            if (string.IsNullOrEmpty(deviceId)) { reason = "端点没找到"; return false; }
            IntPtr factory = AudioPolicyFactory();
            if (factory == IntPtr.Zero)
            {
                reason = string.IsNullOrEmpty(LastPolicyError) ? "指派接口不可用" : LastPolicyError;
                return false;
            }
            IntPtr hDevice = IntPtr.Zero;
            try
            {
                string wrappedId = WrapEndpointId(deviceId, flow);
                int hrCreate = WindowsCreateString(wrappedId, (uint)wrappedId.Length, out hDevice);
                if (hrCreate != 0)
                {
                    reason = "还没配好，正在自动重试";
                    Log.Write("WindowsCreateString 设备ID失败 pid=" + processId + " flow=" + flow + " hr=0x" + hrCreate.ToString("X8"));
                    return false;
                }
                IntPtr vtable = Marshal.ReadIntPtr(factory);
                var set = (SetPersistedDelegate)Marshal.GetDelegateForFunctionPointer(
                    Marshal.ReadIntPtr(vtable, 25 * IntPtr.Size), typeof(SetPersistedDelegate));
                bool ok = true;
                for (int role = 0; role < 3; role++)
                {
                    int hr = set(factory, (uint)processId, flow, role, hDevice);
                    if (hr != 0)
                    {
                        ok = false;
                        // 技术返回码只进日志，结果区只说人话
                        reason = hr == unchecked((int)0x80070057)
                            ? "还没开始播放或通话，开始后会自动配置好"
                            : "还没配好，正在自动重试";
                        Log.Write("SetPersistedDefaultAudioEndpoint pid=" + processId + " flow=" + flow +
                                  " role=" + role + " deviceId=" + deviceId + " hr=0x" + hr.ToString("X8"));
                    }
                }
                return ok;
            }
            catch (Exception ex)
            {
                reason = "还没配好，正在自动重试";
                Log.Write("按应用指派失败 pid=" + processId + ": " + ex.Message);
                return false;
            }
            finally { if (hDevice != IntPtr.Zero) WindowsDeleteString(hDevice); }
        }
        // 读回某进程当前指派的端点 ID（验证/日志用），读不到返回 null
        public static string GetPersistedEndpoint(int processId, int flow, int role)
        {
            IntPtr factory = AudioPolicyFactory();
            if (factory == IntPtr.Zero) return null;
            IntPtr hDevice = IntPtr.Zero;
            try
            {
                IntPtr vtable = Marshal.ReadIntPtr(factory);
                var get = (GetPersistedDelegate)Marshal.GetDelegateForFunctionPointer(
                    Marshal.ReadIntPtr(vtable, 26 * IntPtr.Size), typeof(GetPersistedDelegate));
                if (get(factory, (uint)processId, flow, role, out hDevice) != 0 || hDevice == IntPtr.Zero)
                    return null;
                uint len;
                IntPtr buf = WindowsGetStringRawBuffer(hDevice, out len);
                return buf == IntPtr.Zero ? null : UnwrapEndpointId(Marshal.PtrToStringUni(buf, (int)len));
            }
            catch (Exception ex)
            {
                Log.Write("读按应用指派失败 pid=" + processId + ": " + ex.Message);
                return null;
            }
            finally { if (hDevice != IntPtr.Zero) WindowsDeleteString(hDevice); }
        }

        // 按 exe 名静音/解除该进程全部音频会话。返回命中的会话数，-1 出错。
        public static int SetProcessMute(string exeName, bool mute)
        {
            if (string.IsNullOrEmpty(exeName) || IsProtectedProcess(exeName)) return 0;
            int hit = 0;
            try
            {
                Guid ctx = Guid.Empty;
                foreach (SessionInfo s in AllSessions())
                {
                    string n = ProcessName(s.ProcessId);
                    if (n == null) continue;
                    bool match = TranslatorProcess.IsMatch(exeName)
                        ? TranslatorProcess.IsMatch(n)
                        : string.Equals(n, exeName, StringComparison.OrdinalIgnoreCase);
                    if (!match) continue;
                    if (s.Volume != null && s.Volume.SetMute(mute ? 1 : 0, ref ctx) == 0) hit++;
                }
            }
            catch (Exception ex) { Log.Write("进程静音失败: " + ex.Message); return -1; }
            Log.Write("进程 " + exeName + (mute ? " 静音" : " 解除静音") + "，命中会话 " + hit);
            return hit;
        }
    }
}


namespace VoiceModeSwitcher
{
    // 开机自启：HKCU Run 注册表，启动时带 --tray 直接进托盘常驻自动指派。
    // 存储抽象成接口，自测用内存 mock，不碰真注册表。
    public interface IRunRegistry
    {
        string Get(string valueName);
        void Set(string valueName, string value);
        void Remove(string valueName);
    }
    public class RegistryRunStore : IRunRegistry
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public string Get(string valueName)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                    return key != null ? key.GetValue(valueName) as string : null;
            }
            catch (Exception ex) { Log.Write("读开机自启失败: " + ex.Message); return null; }
        }
        public void Set(string valueName, string value)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                key.SetValue(valueName, value);
        }
        public void Remove(string valueName)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (key != null) key.DeleteValue(valueName, false);
        }
    }
    public class DictionaryRunStore : IRunRegistry
    {
        public readonly Dictionary<string, string> Values = new Dictionary<string, string>();
        public string Get(string valueName)
        { string v; return Values.TryGetValue(valueName, out v) ? v : null; }
        public void Set(string valueName, string value) { Values[valueName] = value; }
        public void Remove(string valueName) { Values.Remove(valueName); }
    }
    public static class AutoStartManager
    {
        public const string ValueName = "VoiceModeSwitcher";
        public static string BuildCommand(string exePath)
        {
            return "\"" + exePath + "\" --tray";
        }
        public static bool IsEnabled(IRunRegistry store, string exePath)
        {
            string v = store.Get(ValueName);
            return !string.IsNullOrEmpty(v) &&
                   v.IndexOf(exePath, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        public static bool SetEnabled(IRunRegistry store, string exePath, bool enable)
        {
            try
            {
                if (enable) store.Set(ValueName, BuildCommand(exePath));
                else store.Remove(ValueName);
                Log.Write("开机自启 " + (enable ? "开" : "关") + " exe=" + exePath);
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("设置开机自启失败: " + ex.Message);
                return false;
            }
        }
        public static string CurrentExePath()
        {
            try { return Process.GetCurrentProcess().MainModule.FileName; }
            catch { return System.Reflection.Assembly.GetExecutingAssembly().Location; }
        }
    }

    // ---- v2.0 预检 + 官方组件一键安装 + 重启续跑 + 设备实测 ----
    public static class ComponentSetup
    {
        public const string BananaPageUrl = "https://vb-audio.com/Voicemeeter/banana.htm";
        public const string CablePageUrl = "https://vb-audio.com/Cable/";
        public class Preflight
        {
            public bool Banana, Line1, SpeechTranslate, WhatsApp, Chrome, Edge, Teams, HasMic, HasHeadphone;
            public int MicCount, SpeakerCount;
            public bool MissingInstallable { get { return !Banana || !Line1; } }
            public List<string> Lines()
            {
                var lines = new List<string>();
                lines.Add("预检结果：");
                lines.Add((Banana ? "✔" : "✘ 缺") + " Voicemeeter Banana" + (Banana ? "" : "（可一键从 VB-Audio 官方站下载安装）"));
                lines.Add((Line1 ? "✔" : "✘ 缺") + " VB-CABLE Line 1" + (Line1 ? "" : "（可一键从 VB-Audio 官方站下载安装）"));
                lines.Add((SpeechTranslate ? "✔" : "⚠ 缺") + " SpeechTranslate" +
                    (SpeechTranslate ? "" : "（无确认的官方公开下载渠道，不自动下载；请安装后打开，本软件会自动配置它）"));
                lines.Add((WhatsApp ? "✔" : "⚠ 未检测到") + " 桌面 WhatsApp（只检测，不强制安装；网页版也可）");
                lines.Add((Chrome ? "✔" : "⚠ 未检测到") + " Chrome（只检测，不强制安装）");
                lines.Add((Edge ? "✔" : "⚠ 未检测到") + " Edge（只检测，不强制安装）");
                lines.Add((Teams ? "✔" : "⚠ 未检测到") + " Microsoft Teams（只检测，不强制安装；打开后自动指派）");
                lines.Add((HasMic ? "✔" : "✘ 缺") + " 麦克风（检测到 " + MicCount + " 台真实麦克风）");
                lines.Add((HasHeadphone ? "✔" : "⚠") + " 耳机/音箱（检测到 " + SpeakerCount + " 台" +
                    (HasHeadphone ? "，含耳机" : "，没检测到耳机，翻译时请戴耳机防回环") + "）");
                return lines;
            }
        }
        public static Preflight BuildPreflight(bool banana, bool line1, bool speechTranslate,
            bool whatsapp, bool chrome, bool edge, int micCount, int speakerCount, bool hasHeadphone,
            bool teams = false)
        {
            return new Preflight
            {
                Banana = banana, Line1 = line1, SpeechTranslate = speechTranslate,
                WhatsApp = whatsapp, Chrome = chrome, Edge = edge, Teams = teams,
                MicCount = micCount, SpeakerCount = speakerCount,
                HasMic = micCount > 0, HasHeadphone = hasHeadphone
            };
        }

        public class InstallState
        {
            public string Stage = ""; // installing / waiting-reboot / resume-configure
            public bool PendingBanana, PendingLine1;
            public string CreatedUtc = "";
            public static string StatePath
            { get { return Path.Combine(AppConfig.ConfigDir, "install-state.ini"); } }
            public void SaveTo(string path)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path,
                    "Stage=" + Stage + "\r\nPendingBanana=" + (PendingBanana ? "1" : "0") +
                    "\r\nPendingLine1=" + (PendingLine1 ? "1" : "0") +
                    "\r\nCreatedUtc=" + CreatedUtc + "\r\n", Encoding.UTF8);
            }
            public void Save() { SaveTo(StatePath); }
            public static InstallState LoadFrom(string path)
            {
                try
                {
                    if (!File.Exists(path)) return null;
                    var st = new InstallState();
                    foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        int i = line.IndexOf('='); if (i <= 0) continue;
                        string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                        if (k == "Stage") st.Stage = v;
                        else if (k == "PendingBanana") st.PendingBanana = v == "1";
                        else if (k == "PendingLine1") st.PendingLine1 = v == "1";
                        else if (k == "CreatedUtc") st.CreatedUtc = v;
                    }
                    return string.IsNullOrEmpty(st.Stage) ? null : st;
                }
                catch { return null; }
            }
            public static InstallState Load() { return LoadFrom(StatePath); }
            public static void Clear()
            {
                try { if (File.Exists(StatePath)) File.Delete(StatePath); } catch { }
            }
        }
        // 重启续跑决策：组件齐了继续一键配置；还缺就继续安装；无状态不动作。
        public static string DecideResumeAction(InstallState state, bool banana, bool line1)
        {
            if (state == null) return "none";
            if (banana && line1) return "resume-configure";
            return "install-missing";
        }
        public static bool IsOfficialVbAudioUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            if (uri.Scheme != "https") return false;
            string host = uri.Host.ToLowerInvariant();
            return host == "vb-audio.com" || host.EndsWith(".vb-audio.com");
        }
        // 从官方页面 HTML 解析当前版本 ZIP 链接（不写死版本号），只认 vb-audio.com 域名。
        public static string ParseOfficialDownloadUrl(string html, string fileNamePattern)
        {
            if (string.IsNullOrEmpty(html)) return null;
            var matches = System.Text.RegularExpressions.Regex.Matches(html,
                @"href\s*=\s*[""']([^""']+)[""']", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (System.Text.RegularExpressions.Match m in matches)
            {
                string href = m.Groups[1].Value.Trim();
                if (!System.Text.RegularExpressions.Regex.IsMatch(href, fileNamePattern,
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                string abs = href;
                if (abs.StartsWith("//")) abs = "https:" + abs;
                else if (abs.StartsWith("/")) abs = "https://vb-audio.com" + abs;
                else if (!abs.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    abs = "https://download.vb-audio.com/Download_CABLE/" + abs.TrimStart('.', '/');
                if (IsOfficialVbAudioUrl(abs)) return abs;
            }
            return null;
        }
        public static string FindSetupExe(string dir, bool banana)
        {
            try
            {
                if (!Directory.Exists(dir)) return null;
                string[] exes = Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories);
                string best = null;
                foreach (string exe in exes)
                {
                    string n = Path.GetFileName(exe).ToLowerInvariant();
                    bool hit = banana
                        ? (n.Contains("voicemeeter") && n.Contains("setup"))
                        : (n.Contains("vbcable") && n.Contains("setup"));
                    if (!hit) continue;
                    if (!banana && Environment.Is64BitOperatingSystem && n.Contains("x64")) return exe;
                    if (best == null) best = exe;
                }
                return best;
            }
            catch { return null; }
        }
        private static bool ProcessRunning(string contains)
        {
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try { if (p.ProcessName.ToLowerInvariant().Contains(contains)) return true; }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            return false;
        }
        private static bool AnyPathExists(params string[] paths)
        {
            foreach (string path in paths)
            {
                try
                {
                    string expanded = Environment.ExpandEnvironmentVariables(path);
                    if (File.Exists(expanded) || Directory.Exists(expanded)) return true;
                }
                catch { }
            }
            return false;
        }
        private static bool RegistryAppPathExists(string exeName)
        {
            string[] roots = { @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\",
                               @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\" };
            foreach (string root in roots)
                foreach (RegistryHive hive in new RegistryHive[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default))
                        using (RegistryKey key = baseKey.OpenSubKey(root + exeName, false))
                            if (key != null && key.GetValue("") != null) return true;
                    }
                    catch { }
            return false;
        }
        public static bool SpeechTranslateInstalled()
        {
            return TranslatorProcess.FindRunningExeName() != null || AnyPathExists(
                @"C:\software\SpeechTranslatePro", @"D:\software\SpeechTranslatePro",
                @"%ProgramFiles%\SpeechTranslate", @"%ProgramFiles(x86)%\SpeechTranslate",
                @"%LOCALAPPDATA%\SpeechTranslate", @"%APPDATA%\SpeechTranslate");
        }
        public static bool WhatsAppInstalled()
        {
            return ProcessRunning("whatsapp") || RegistryAppPathExists("WhatsApp.exe") || AnyPathExists(
                @"%LOCALAPPDATA%\WhatsApp\WhatsApp.exe", @"%ProgramFiles%\WhatsApp\WhatsApp.exe",
                @"%LOCALAPPDATA%\Packages\5319275A.WhatsAppDesktop_cv1g1gvanyjgm");
        }
        public static bool ChromeInstalled()
        {
            return ProcessRunning("chrome") || RegistryAppPathExists("chrome.exe") || AnyPathExists(
                @"%ProgramFiles%\Google\Chrome\Application\chrome.exe",
                @"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe",
                @"%LOCALAPPDATA%\Google\Chrome\Application\chrome.exe");
        }
        public static bool EdgeInstalled()
        {
            return ProcessRunning("msedge") || RegistryAppPathExists("msedge.exe") || AnyPathExists(
                @"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe",
                @"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe");
        }
        public static bool TeamsInstalled()
        {
            // 新版 ms-teams.exe（MSIX 包 MSTeams）与旧版 Teams.exe（%LOCALAPPDATA%\Microsoft\Teams）都覆盖
            return ProcessRunning("ms-teams") || ProcessRunning("teams") ||
                RegistryAppPathExists("ms-teams.exe") || RegistryAppPathExists("Teams.exe") ||
                AnyPathExists(
                    @"%LOCALAPPDATA%\Microsoft\Teams\current\Teams.exe",
                    @"%LOCALAPPDATA%\Packages\MSTeams_8wekyb3d8bbwe",
                    @"%ProgramFiles%\WindowsApps\MSTeams_8wekyb3d8bbwe");
        }
        // 下载官方 ZIP -> 解压 -> 管理员引导安装。失败/拒绝权限返回人话原因，绝不假装装好。
        public static bool DownloadAndInstall(bool banana, out string message)
        {
            string label = banana ? "Voicemeeter Banana" : "VB-CABLE Line 1";
            string pageUrl = banana ? BananaPageUrl : CablePageUrl;
            string pattern = banana ? @"VoicemeeterSetup[^""']*\.zip" : @"VBCABLE_Driver_Pack[^""']*\.zip";
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string html;
                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "VoiceModeSwitcher/2.4");
                    html = client.DownloadString(pageUrl);
                }
                string zipUrl = ParseOfficialDownloadUrl(html, pattern);
                if (zipUrl == null)
                {
                    // 官方页面结构变化时退到官方下载目录的已知包名，域名仍严格校验
                    zipUrl = banana
                        ? "https://download.vb-audio.com/Download_CABLE/VoicemeeterSetup_v2130.zip"
                        : "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack45.zip";
                    if (!IsOfficialVbAudioUrl(zipUrl)) zipUrl = null;
                }
                if (zipUrl == null)
                { message = label + "：没在 VB-Audio 官方页面找到下载链接，请点手动下载按钮。"; return false; }
                string workDir = Path.Combine(AppConfig.ConfigDir, "installers",
                    (banana ? "banana-" : "cable-") + DateTime.Now.ToString("yyyyMMddHHmmss"));
                Directory.CreateDirectory(workDir);
                string zipPath = Path.Combine(workDir, Path.GetFileName(new Uri(zipUrl).AbsolutePath));
                Log.Write("下载官方组件 " + label + " 来源=" + zipUrl);
                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "VoiceModeSwitcher/2.4");
                    client.DownloadFile(zipUrl, zipPath);
                }
                string extractDir = Path.Combine(workDir, "extracted");
                ZipFile.ExtractToDirectory(zipPath, extractDir);
                string setup = FindSetupExe(extractDir, banana);
                if (setup == null)
                { message = label + "：官方包下载好了但没找到安装程序，请点手动下载按钮按官网说明安装。"; return false; }
                Log.Write("引导安装 " + label + " setup=" + setup);
                var psi = new ProcessStartInfo(setup)
                {
                    UseShellExecute = true,
                    Verb = "runas", // 请求管理员权限（驱动安装必需）
                    WorkingDirectory = Path.GetDirectoryName(setup)
                };
                using (Process proc = Process.Start(psi))
                {
                    if (proc == null) { message = label + "：安装程序没启动起来，请点手动下载按钮。"; return false; }
                    proc.WaitForExit();
                    Log.Write(label + " 安装程序退出码=" + proc.ExitCode);
                }
                message = label + " 安装程序已运行完（来源：VB-Audio 官方站 " + zipUrl + "），驱动需要重启电脑才生效。";
                return true;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                message = ex.NativeErrorCode == 1223
                    ? label + "：你拒绝了管理员权限，没有安装。可以再点一键配置重试，或点手动下载按钮自己装。"
                    : label + "：安装没成功（" + ex.Message + "），请点手动下载按钮按官网说明安装。";
                Log.Write("安装 " + label + " 失败 Win32=" + ex.NativeErrorCode + " " + ex.Message);
                return false;
            }
            catch (Exception ex)
            {
                message = label + "：下载/安装没成功（" + ex.Message + "），请检查网络，或点手动下载按钮从 VB-Audio 官方站下载。";
                Log.Write("安装 " + label + " 失败: " + ex);
                return false;
            }
        }
    }

    // 设备实测判定（纯逻辑可自测）：麦克风峰值哪台有信号、耳机测试音确认。
    public static class DeviceTest
    {
        public class MicPeak { public string Name = ""; public float Peak; }
        // 返回：selected-ok / suggest:<name> / no-signal
        public static string DecideMicTest(string selectedName, List<MicPeak> peaks)
        {
            MicPeak best = null, selected = null;
            if (peaks != null)
                foreach (MicPeak p in peaks)
                {
                    if (best == null || p.Peak > best.Peak) best = p;
                    if (string.Equals(p.Name, selectedName, StringComparison.OrdinalIgnoreCase)) selected = p;
                }
            if (best == null || best.Peak < 0.02f) return "no-signal";
            if (selected != null && selected.Peak >= 0.02f && selected.Peak >= best.Peak * 0.5f)
                return "selected-ok";
            return "suggest:" + best.Name;
        }
    }
}

namespace VoiceModeSwitcher
{

    // 窗口分辨率适配：可拖拽缩放、打开不超出屏幕工作区（任务栏以上）、记住大小位置。
    // 纯计算部分可自测；小分辨率/高缩放（125%/150%）下窗口钳制在工作区内，内容靠滚动看全。
    public static class WindowFit
    {
        // 期望尺寸钳制：不小于最小尺寸、不超过工作区（留 8px 边距）；工作区比最小尺寸还小时以工作区为准
        public static Size FitSize(Size desired, Size minimum, Rectangle work)
        {
            int maxW = Math.Max(200, work.Width - 8), maxH = Math.Max(200, work.Height - 8);
            int w = Math.Min(Math.Max(desired.Width, Math.Min(minimum.Width, maxW)), maxW);
            int h = Math.Min(Math.Max(desired.Height, Math.Min(minimum.Height, maxH)), maxH);
            return new Size(w, h);
        }
        // 位置钳制：整窗留在工作区内；保存位置失效（换显示器）时拉回可见区
        public static Point FitLocation(Point loc, Size size, Rectangle work)
        {
            int x = Math.Max(work.Left, Math.Min(loc.X, work.Right - size.Width));
            int y = Math.Max(work.Top, Math.Min(loc.Y, work.Bottom - size.Height));
            return new Point(x, y);
        }
        // 等比例缩放系数：小屏按工作区等比缩小字号/按钮/间距，大屏保持设计尺寸（不放大）
        public static float ScaleFor(Rectangle work, Size design)
        {
            float sx = (work.Width * 0.94f) / Math.Max(1, design.Width);
            float sy = (work.Height * 0.94f) / Math.Max(1, design.Height);
            float scale = Math.Min(1f, Math.Min(sx, sy));
            return Math.Max(0.6f, scale);
        }
        // 控件建完后调用：整窗等比例缩放并居中，缩放后不裁切不变形
        public static void ApplyScale(Form f, Size design)
        {
            Rectangle work;
            try { work = Screen.FromControl(f).WorkingArea; }
            catch { work = Screen.PrimaryScreen.WorkingArea; }
            float scale = ScaleFor(work, design);
            if (scale < 0.99f)
            {
                f.Scale(new SizeF(scale, scale));
                f.ClientSize = new Size((int)(design.Width * scale), (int)(design.Height * scale));
                f.AutoScrollMinSize = new Size((int)(design.Width * scale), (int)(design.Height * scale));
                f.Location = CenterLocation(f.Size, work);
                Log.Write("窗口等比例缩放 scale=" + scale.ToString("0.00") +
                          " work=" + work.Width + "x" + work.Height);
            }
        }
        public static Point CenterLocation(Size size, Rectangle work)
        {
            return new Point(work.Left + Math.Max(0, (work.Width - size.Width) / 2),
                             work.Top + Math.Max(0, (work.Height - size.Height) / 2));
        }
        // 打开窗口时调用：可缩放边框 + 适配工作区 + 恢复记住的大小位置（没有就居中）
        public static void Apply(Form f, Size desiredClient, Size minimumClient,
                                 int savedX, int savedY, int savedW, int savedH)
        {
            f.FormBorderStyle = FormBorderStyle.Sizable;
            f.MaximizeBox = true;
            f.MinimizeBox = true;
            Rectangle work;
            try { work = Screen.FromControl(f).WorkingArea; }
            catch { work = Screen.PrimaryScreen.WorkingArea; }
            // 边框/标题栏占用：客户区期望 + 非客户区差值一起钳制，保证整窗不超出工作区
            int chromeW = Math.Max(0, f.Width - f.ClientSize.Width);
            int chromeH = Math.Max(0, f.Height - f.ClientSize.Height);
            Size want = (savedW > 0 && savedH > 0) ? new Size(savedW, savedH) : desiredClient;
            Size client = FitSize(want, minimumClient,
                new Rectangle(work.X, work.Y, work.Width - chromeW, work.Height - chromeH));
            f.MinimumSize = new Size(Math.Min(minimumClient.Width + chromeW, work.Width),
                                     Math.Min(minimumClient.Height + chromeH, work.Height));
            f.MaximumSize = new Size(work.Width, work.Height);
            f.ClientSize = client;
            f.StartPosition = FormStartPosition.Manual;
            f.Location = (savedW > 0 && savedH > 0)
                ? FitLocation(new Point(savedX, savedY), f.Size, work)
                : CenterLocation(f.Size, work);
        }
    }

    // 软件图标：嵌入 exe 的 Logo（深蓝底+绿色声波+切换箭头），窗口/任务栏/托盘共用
    public static class AppIcon
    {
        private static Icon cached;
        public static Icon Get()
        {
            if (cached != null) return cached;
            try { cached = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { cached = null; }
            if (cached == null) cached = SystemIcons.Application;
            return cached;
        }
        public static void Apply(Form f) { try { f.Icon = Get(); } catch { } }
    }

    // 全窗口统一深色风格（与预览图一致）：深蓝灰底、白字、绿色高亮、圆角大按钮
    public static class UiTheme
    {
        public static readonly Color Bg = Color.FromArgb(22, 32, 43);
        public static readonly Color Card = Color.FromArgb(34, 48, 63);
        public static readonly Color Muted = Color.FromArgb(159, 179, 200);
        public static readonly Color Green = Color.FromArgb(32, 199, 120);
        public static readonly Color GreenText = Color.FromArgb(140, 240, 180);
        public static readonly Color WarnText = Color.FromArgb(255, 190, 90);
        public static readonly Color ErrorText = Color.FromArgb(255, 150, 150);
        public static Font Font(float size, bool bold)
        {
            return new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
        }
        public static void StyleForm(Form f)
        {
            f.BackColor = Bg;
            f.ForeColor = Color.White;
            f.Font = Font(11f, false);
            f.AutoScaleMode = AutoScaleMode.Dpi;
        }
        public static Label MakeLabel(string text, float size, bool bold, Color color)
        {
            return new Label
            {
                Text = text, Font = Font(size, bold), ForeColor = color, BackColor = Bg,
                AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = false
            };
        }
        public static Button MakeButton(string text, bool primary, bool warn, float size)
        {
            var b = new Button
            {
                Text = text, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 8, 4),
                Font = Font(size, primary), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                BackColor = primary ? Color.FromArgb(20, 107, 58) : warn ? Color.FromArgb(74, 52, 18) : Card,
                ForeColor = primary ? Color.White : warn ? Color.FromArgb(255, 205, 120) : Color.White,
                UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderColor = primary ? Color.FromArgb(46, 204, 113) : warn ? Color.FromArgb(160, 110, 40) : Color.FromArgb(62, 80, 99);
            b.FlatAppearance.BorderSize = primary ? 2 : 1;
            b.Resize += (sender, e) =>
            {
                try
                {
                    using (var path = ToggleSwitch.RoundedRect(new Rectangle(0, 0, b.Width, b.Height), 14))
                        b.Region = new Region(path);
                }
                catch { }
            };
            return b;
        }
        public static ComboBox MakeCombo()
        {
            return new ComboBox
            {
                Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4),
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                BackColor = Card, ForeColor = Color.White, Font = Font(12f, false),
                DropDownWidth = 640, IntegralHeight = false, DropDownHeight = 320
            };
        }
        // 单列流式布局：行高自适应，文字换行不裁切，DPI 缩放下也不溢出
        public static TableLayoutPanel MakeColumnLayout()
        {
            var t = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, AutoScroll = true,
                BackColor = Bg, Padding = new Padding(24, 18, 24, 18)
            };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            return t;
        }
        public static void AddRow(TableLayoutPanel t, Control c, int height)
        {
            int row = t.RowCount;
            t.RowCount = row + 1;
            t.RowStyles.Add(height > 0 ? new RowStyle(SizeType.Absolute, height) : new RowStyle(SizeType.AutoSize));
            t.Controls.Add(c, 0, row);
        }
        public static TableLayoutPanel MakeButtonRow(params Control[] controls)
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, BackColor = Bg, Margin = new Padding(0) };
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            foreach (Control c in controls)
            {
                t.ColumnCount++;
                t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / controls.Length));
                t.Controls.Add(c, t.ColumnCount - 1, 0);
            }
            return t;
        }
    }

    public class ToggleSwitch : Control
    {
        private bool isOn;
        public event EventHandler CheckedChanged;
        public bool Checked
        {
            get { return isOn; }
            set { if (isOn != value) { isOn = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); } }
        }
        public void SetCheckedSilent(bool v) { isOn = v; Invalidate(); }
        public ToggleSwitch()
        {
            Size = new Size(76, 42);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Click += (s, e) => Checked = !Checked;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.FromArgb(34, 48, 63));
            Color track = isOn ? Color.FromArgb(32, 199, 120) : Color.FromArgb(62, 80, 99);
            using (var brush = new SolidBrush(track))
            using (var path = RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), Height / 2))
                g.FillPath(brush, path);
            int d = Height - 8;
            int x = isOn ? Width - d - 4 : 4;
            using (var brush = new SolidBrush(Color.White))
                g.FillEllipse(brush, x, 4, d, d);
        }
        internal static System.Drawing.Drawing2D.GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    public class GainSlider : Control
    {
        private int val;
        public int Minimum = -30, Maximum = 12;
        public event EventHandler ValueChanged;
        public int Value
        {
            get { return val; }
            set { int v = Math.Max(Minimum, Math.Min(Maximum, value)); if (val != v) { val = v; Invalidate(); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); } }
        }
        public void SetValueSilent(int v) { val = Math.Max(Minimum, Math.Min(Maximum, v)); Invalidate(); }
        public GainSlider()
        {
            Size = new Size(520, 34);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        private void SetFromX(int x)
        {
            double ratio = Math.Max(0, Math.Min(1, (double)(x - 14) / (Width - 28)));
            Value = Minimum + (int)Math.Round(ratio * (Maximum - Minimum));
        }
        protected override void OnMouseDown(MouseEventArgs e) { SetFromX(e.X); Capture = true; }
        protected override void OnMouseMove(MouseEventArgs e) { if (Capture && e.Button == MouseButtons.Left) SetFromX(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { Capture = false; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.FromArgb(34, 48, 63));
            int cy = Height / 2;
            using (var pen = new Pen(Color.FromArgb(62, 80, 99), 7)) { pen.StartCap = pen.EndCap = System.Drawing.Drawing2D.LineCap.Round; g.DrawLine(pen, 14, cy, Width - 14, cy); }
            double ratio = (double)(val - Minimum) / (Maximum - Minimum);
            int x = 14 + (int)(ratio * (Width - 28));
            using (var pen = new Pen(Color.FromArgb(32, 199, 120), 7)) { pen.StartCap = pen.EndCap = System.Drawing.Drawing2D.LineCap.Round; g.DrawLine(pen, 14, cy, x, cy); }
            using (var brush = new SolidBrush(Color.White)) g.FillEllipse(brush, x - 13, cy - 13, 26, 26);
        }
    }

    public class ModeCard : Control
    {
        public string Icon = "", Title = "", Hint = "";
        public bool Selected;
        public ModeCard()
        {
            Size = new Size(184, 150);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(22, 32, 43));
            Color fill = Selected ? Color.FromArgb(20, 107, 58) : Color.FromArgb(34, 48, 63);
            using (var brush = new SolidBrush(fill))
            using (var path = ToggleSwitch.RoundedRect(new Rectangle(1, 1, Width - 3, Height - 3), 18))
                g.FillPath(brush, path);
            if (Selected)
                using (var pen = new Pen(Color.FromArgb(46, 204, 113), 3))
                using (var path = ToggleSwitch.RoundedRect(new Rectangle(2, 2, Width - 5, Height - 5), 18))
                    g.DrawPath(pen, path);
            var center = new StringFormat { Alignment = StringAlignment.Center };
            using (var f = new Font("Microsoft YaHei UI", 26f, FontStyle.Bold))
            using (var b = new SolidBrush(Selected ? Color.White : Color.FromArgb(159, 179, 200)))
                g.DrawString(Icon, f, b, new RectangleF(0, 10, Width, 48), center);
            using (var f = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold))
            using (var b = new SolidBrush(Color.White))
                g.DrawString(Title, f, b, new RectangleF(0, 62, Width, 34), center);
            using (var f = new Font("Microsoft YaHei UI", 11f))
            using (var b = new SolidBrush(Selected ? Color.FromArgb(190, 240, 210) : Color.FromArgb(159, 179, 200)))
                g.DrawString(Hint, f, b, new RectangleF(4, 98, Width - 8, 48), center);
        }
    }

    public class MainForm : Form
    {
        private static readonly Color Bg = Color.FromArgb(22, 32, 43);
        private static readonly Color Card = Color.FromArgb(34, 48, 63);
        private static readonly Color Muted = Color.FromArgb(159, 179, 200);
        private readonly IVoicemeeterClient vm;
        private readonly AppConfig cfg;
        private readonly ModeCard[] modeCards = new ModeCard[2];
        private ToggleSwitch myToggle, webToggle, otherToggle;
        private GainSlider mySlider, webSlider, otherSlider;
        private Label statusLabel, webWarnLabel, deviceLabel, connLabel, myHintLabel;
        private Panel statusPanel;
        private int statusBaseY, statusBaseHeight = 52, formBaseHeight = 872;
        private enum StatusLevel { Success, Warning, Error }
        private CheckBox monitorCheck;
        private CheckBox autoStartCheck;
        private CheckBox autoUpdateCheck;
        private ToolStripMenuItem trayAutoUpdateItem;
        private bool updateChecking = false;
        private readonly string updatedFromVersion;
        private bool updating;
        private int lastRoutingMode = -1; // 按软件指派只在模式变化时立即执行，避免拖滑杆反复调用
        // 常驻监测：WhatsApp/Chrome/Edge/Teams 打开或开始出声就自动指派，失败自动重试
        private readonly AppAudioRouting.AppMonitor appMonitor = new AppAudioRouting.AppMonitor();
        // A1 输出失效自动修复（节流/黑名单/切回状态都在修复器里，常驻监测共用一个实例）
        private readonly A1OutputRepairer a1Repairer = new A1OutputRepairer();
        private System.Windows.Forms.Timer monitorTimer;
        private NotifyIcon trayIcon;
        private ToolStripMenuItem trayAutoStartItem;
        private bool exiting = false;
        private bool trayBalloonShown = false;
        private bool? translatorWasRunning = null;
        private readonly List<int> hotkeyIds = new List<int>();

        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public MainForm(IVoicemeeterClient vm, AppConfig cfg) : this(vm, cfg, false, "") { }
        public MainForm(IVoicemeeterClient vm, AppConfig cfg, bool startInTray)
            : this(vm, cfg, startInTray, "") { }
        public MainForm(IVoicemeeterClient vm, AppConfig cfg, bool startInTray, string updatedFromVersion)
        {
            this.vm = vm; this.cfg = cfg; this.updatedFromVersion = updatedFromVersion;
            Text = "一键声音模式 " + AutoUpdater.DisplayVersion;
            ClientSize = new Size(640, 872);
            AutoScroll = true; // 小分辨率/高缩放下窗口缩到工作区内，内容滚动看全
            AutoScrollMinSize = new Size(640, 900);
            BackColor = Bg;
            ForeColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 11f);
            AutoScaleMode = AutoScaleMode.Dpi;
            WindowFit.Apply(this, new Size(640, 872), new Size(420, 480), cfg.MainWinX, cfg.MainWinY, cfg.MainWinW, cfg.MainWinH);

            Controls.Add(new Label { Text = "一键声音模式", Location = new Point(28, 18), AutoSize = true, Font = new Font("Microsoft YaHei UI", 24f, FontStyle.Bold), ForeColor = Color.White });
            Controls.Add(new Label { Text = "点一个模式，声音自动切换好　·　" + AutoUpdater.DisplayVersion + "　·　快捷键 Ctrl+Alt+1/2", Location = new Point(30, 66), AutoSize = true, Font = new Font("Microsoft YaHei UI", 12f), ForeColor = Muted });
            connLabel = new Label { Location = new Point(400, 26), Size = new Size(212, 30), TextAlign = ContentAlignment.MiddleRight, Font = new Font("Microsoft YaHei UI", 11.5f) };
            Controls.Add(connLabel);

            string[] icons = { "译", "麦" };
            string[] names = { "翻译模式", "正常模式" };
            string[] hints = { "对方只听英语\n不听中文", "对方听你的原声\n共享网页声开下面开关" };
            for (int i = 0; i < 2; i++)
            {
                int idx = i;
                var card = new ModeCard { Icon = icons[i], Title = names[i], Hint = hints[i], Location = new Point(28 + i * 300, 104), Size = new Size(284, 150) };
                card.Click += (s, e) => SwitchMode((VoiceMode)idx);
                modeCards[i] = card;
                Controls.Add(card);
            }

            int y = 272;
            Label dummyHint;
            AddControlCard("我的声音", "翻译模式下是合成的英语", ref y, out myToggle, out mySlider, out myHintLabel);
            AddControlCard("网页声音给对方（共享）", "打开=共享网页声音给对方；关掉对方听不到网页", ref y, out webToggle, out webSlider, out dummyHint);
            // 黄色提示预留独立一行（开/关都占位，布局不跳动），完整显示在两张卡片之间，不与卡片重叠
            webWarnLabel = new Label { Text = "", Location = new Point(48, y - 10), Size = new Size(544, 24), ForeColor = Color.FromArgb(255, 190, 90), Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold), BackColor = Bg };
            Controls.Add(webWarnLabel);
            y += 26;
            AddControlCard("对方声音", "对方说话在你耳机里的大小", ref y, out otherToggle, out otherSlider, out dummyHint);

            monitorCheck = new CheckBox { Text = "听一下我的英文播报", Location = new Point(28, y + 2), AutoSize = true, ForeColor = Color.White, Font = new Font("Microsoft YaHei UI", 12f) };
            monitorCheck.CheckedChanged += (s, e) => { if (!updating) { cfg.MonitorEnglish = monitorCheck.Checked; SaveAndApply(); } };
            Controls.Add(monitorCheck);
            autoStartCheck = new CheckBox { Text = "开机自动启动", Location = new Point(272, y + 2), AutoSize = true, ForeColor = Color.White, Font = new Font("Microsoft YaHei UI", 12f) };
            autoStartCheck.CheckedChanged += (s, e) => { if (!updating) SetAutoStart(autoStartCheck.Checked); };
            Controls.Add(autoStartCheck);
            autoUpdateCheck = new CheckBox { Text = "自动更新", Location = new Point(448, y + 2), AutoSize = true, ForeColor = Color.White, Font = new Font("Microsoft YaHei UI", 12f) };
            autoUpdateCheck.CheckedChanged += (s, e) => { if (!updating) SetAutoUpdate(autoUpdateCheck.Checked); };
            Controls.Add(autoUpdateCheck);
            y += 40;

            AddDarkButton("设备设置", 28, y, false, (s, e) => OpenWizard(), 138);
            AddDarkButton("使用清单", 174, y, false, (s, e) => new ChecklistForm(vm).ShowDialog(this), 138);
            AddDarkButton("检查更新", 320, y, false, (s, e) => CheckUpdate(true), 138);
            AddDarkButton("声音异常？点此重置", 466, y, true, (s, e) => ResetEngine(), 146);
            y += 64;

            statusBaseY = y;
            statusPanel = new Panel { Location = new Point(28, y), Size = new Size(584, statusBaseHeight), BackColor = Color.FromArgb(16, 54, 34) };
            statusLabel = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(14, 6, 14, 6), Font = new Font("Microsoft YaHei UI", 12f), ForeColor = Color.FromArgb(140, 240, 180), BackColor = Color.Transparent, AutoEllipsis = false };
            statusPanel.Controls.Add(statusLabel);
            Controls.Add(statusPanel);
            y += 64;

            deviceLabel = new Label { Location = new Point(28, y), Size = new Size(584, 28), TextAlign = ContentAlignment.MiddleCenter, ForeColor = Muted, Font = new Font("Microsoft YaHei UI", 10.5f), AutoEllipsis = true };
            Controls.Add(deviceLabel);

            myToggle.CheckedChanged += (s, e) => { if (!updating) { cfg.MyOn = myToggle.Checked; SaveAndApply(); } };
            webToggle.CheckedChanged += (s, e) => { if (!updating) { cfg.WebOnByMode[(int)cfg.Mode] = webToggle.Checked; SaveAndApply(); } };
            otherToggle.CheckedChanged += (s, e) => { if (!updating) { cfg.OtherOn = otherToggle.Checked; SaveAndApply(); } };
            mySlider.ValueChanged += (s, e) => { if (!updating) { cfg.MyGain = mySlider.Value; SaveAndApply(); } };
            webSlider.ValueChanged += (s, e) => { if (!updating) { cfg.WebGain = webSlider.Value; SaveAndApply(); } };
            otherSlider.ValueChanged += (s, e) => { if (!updating) { cfg.OtherGain = otherSlider.Value; SaveAndApply(); } };

            Load += (s, e) =>
            {
                RefreshUi();
                RegisterHotkeys();
                SetupTray();
                StartMonitor();
                var installState = ComponentSetup.InstallState.Load();
                if (startInTray && installState == null) { HideToTray(false); }
                if (installState != null)
                {
                    // 驱动安装重启后自动继续一键配置（无人值守自助，不用远程协助）
                    Log.Write("检测到安装续跑状态 stage=" + installState.Stage + "，打开向导自动继续");
                    SetStatus("重启后自动继续配置，请稍等…", false);
                    OpenWizard(true);
                }
                else if (!vm.Available)
                    SetStatus("还没连上 Voicemeeter：" + vm.LastError + " 点「设备设置」按提示处理。", true);
                else if (!cfg.WizardDone)
                    OpenWizard();
                else
                    SaveAndApply(true);
                if (!string.IsNullOrEmpty(updatedFromVersion))
                    SetStatus("✔ 已自动更新到 " + AutoUpdater.DisplayVersion + "，原模式与配置已恢复。", false);
                // 启动时检查更新（每天一次，无网络静默跳过）
                if (cfg.AutoUpdate && AutoUpdater.CheckDue(
                        cfg.LastUpdateCheckTicks > 0 ? new DateTime(cfg.LastUpdateCheckTicks, DateTimeKind.Utc) : DateTime.MinValue,
                        DateTime.UtcNow))
                    CheckUpdate(false);
            };
            FormClosing += (s, e) =>
            {
                if (!exiting)
                {
                    RememberMainBounds();
                    // 点 X 只收进托盘，常驻自动指派继续工作；真正退出走托盘右键「退出」
                    e.Cancel = true;
                    HideToTray(true);
                    return;
                }
                foreach (int id in hotkeyIds) UnregisterHotKey(Handle, id);
                if (monitorTimer != null) monitorTimer.Stop();
                if (trayIcon != null) { trayIcon.Visible = false; trayIcon.Dispose(); }
                cfg.Save();
                Log.Write("退出软件（已指派的持久设置保留，不撤销）");
            };
            Resize += (s, e) =>
            {
                if (WindowState == FormWindowState.Minimized) HideToTray(true);
            };
            ResizeEnd += (s, e) => RememberMainBounds();
            Move += (s, e) => { if (WindowState == FormWindowState.Normal && Visible) RememberMainBounds(false); };
            AppIcon.Apply(this);
            WindowFit.ApplyScale(this, new Size(640, 872));
        }

        private void RememberMainBounds() { RememberMainBounds(true); }
        private void RememberMainBounds(bool save)
        {
            if (WindowState != FormWindowState.Normal) return;
            cfg.MainWinX = Location.X; cfg.MainWinY = Location.Y;
            cfg.MainWinW = ClientSize.Width; cfg.MainWinH = ClientSize.Height;
            if (save) cfg.Save();
        }
        private void AddControlCard(string title, string hint, ref int y, out ToggleSwitch toggle, out GainSlider slider, out Label hintLabel)
        {
            var panel = new Panel { Location = new Point(28, y), Size = new Size(584, 104), BackColor = Card };
            panel.Controls.Add(new Label { Text = title, Location = new Point(20, 12), AutoSize = true, Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold), ForeColor = Color.White, BackColor = Card });
            hintLabel = new Label { Text = hint, Location = new Point(20, 46), AutoSize = true, Font = new Font("Microsoft YaHei UI", 10.5f), ForeColor = Muted, BackColor = Card };
            panel.Controls.Add(hintLabel);
            toggle = new ToggleSwitch { Location = new Point(484, 14), BackColor = Card };
            panel.Controls.Add(toggle);
            slider = new GainSlider { Location = new Point(20, 66), Size = new Size(544, 32), BackColor = Card };
            panel.Controls.Add(slider);
            Controls.Add(panel);
            y += 118;
        }
        private void AddDarkButton(string text, int x, int y, bool warn, EventHandler onClick, int width = 184)
        {
            var b = new Button
            {
                Text = text, Location = new Point(x, y), Size = new Size(width, 50),
                Font = new Font("Microsoft YaHei UI", 12f),
                BackColor = warn ? Color.FromArgb(74, 52, 18) : Card,
                ForeColor = warn ? Color.FromArgb(255, 205, 120) : Color.White,
                FlatStyle = FlatStyle.Flat
            };
            b.FlatAppearance.BorderColor = warn ? Color.FromArgb(160, 110, 40) : Color.FromArgb(62, 80, 99);
            b.Click += onClick;
            Controls.Add(b);
        }
        private void ResetEngine()
        {
            if (!vm.Available) { SetStatus("Voicemeeter 没连上，无法重置。先点「设备设置」检查。", true); return; }
            bool ok = vm.RestartEngine();
            SetStatus(ok ? "已重启音频引擎，等两秒再说话测试。" : "重启音频引擎失败，请手动打开 Voicemeeter 检查。", !ok);
            Log.Write("Command.Restart 结果=" + ok);
            if (ok)
            {
                var t = new System.Windows.Forms.Timer { Interval = 2200 };
                t.Tick += (s, e) => { t.Stop(); SaveAndApply(true, true); };
                t.Start();
            }
        }
        private void RegisterHotkeys()
        {
            for (int i = 0; i < 2; i++)
            {
                int id = 100 + i;
                if (RegisterHotKey(Handle, id, 0x0002 | 0x0001, (uint)(0x31 + i))) hotkeyIds.Add(id);
                else Log.Write("快捷键 Ctrl+Alt+" + (i + 1) + " 注册失败（可能被占用）");
            }
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312)
            {
                int id = m.WParam.ToInt32();
                if (id >= 100 && id <= 101) SwitchMode((VoiceMode)(id - 100));
            }
            base.WndProc(ref m);
        }
        public void SwitchMode(VoiceMode mode)
        {
            if (mode == VoiceMode.Share) { mode = VoiceMode.Normal; cfg.WebOnByMode[1] = true; }
            cfg.Mode = mode;
            RefreshUi();
            SaveAndApply(true, true); // 切模式时先查 A1，失效自动修复再应用模式
        }

        // A1 健康检测+自动修复：枚举已连接输出端点与 Voicemeeter 输出，失效自动改选/重启/读回。
        // 返回修复结果（健康/节流时 Message 为空）；cfg 没保存过耳机时把修复选中的存下来。
        private A1Result CheckA1(bool force)
        {
            if (!vm.Available) return null;
            var outputs = vm.OutputDevices();
            var connected = new List<string>();
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(CoreAudio.ERender))
                connected.Add(e.FriendlyName);
            A1Result r = a1Repairer.Ensure(vm, outputs, connected,
                () => { var ep = CoreAudio.DefaultEndpoint(CoreAudio.ERender); return ep != null ? ep.FriendlyName : ""; },
                cfg.SpeakerName, cfg.SpeakerHardwareId, force, DateTime.UtcNow, 1500);
            if (r != null && r.Action != A1Action.None && r.Action != A1Action.Throttled)
                Log.Write("A1 检测 state=" + r.State + " action=" + r.Action + " current=" + r.CurrentName +
                          " candidate=" + (r.Candidate != null ? r.Candidate.Name : "(无)"));
            if (r != null && (r.Action == A1Action.Repaired || r.Action == A1Action.SwitchedBack) &&
                string.IsNullOrEmpty(cfg.SpeakerName) && r.Candidate != null)
            {
                cfg.SpeakerName = r.Candidate.Name;
                cfg.SpeakerHardwareId = r.Candidate.HardwareId;
                cfg.Save();
                RefreshUi();
            }
            return r;
        }
        private static StatusLevel A1Level(A1Result r)
        {
            return r.Action == A1Action.Repaired || r.Action == A1Action.SwitchedBack
                ? StatusLevel.Success : StatusLevel.Warning;
        }
        private void RefreshUi()
        {
            updating = true;
            for (int i = 0; i < 2; i++) { modeCards[i].Selected = (int)cfg.Mode == i; modeCards[i].Invalidate(); }
            myToggle.SetCheckedSilent(cfg.MyOn);
            webToggle.SetCheckedSilent(cfg.WebOnByMode[(int)cfg.Mode]);
            otherToggle.SetCheckedSilent(cfg.OtherOn);
            mySlider.SetValueSilent((int)Math.Round(cfg.MyGain));
            webSlider.SetValueSilent((int)Math.Round(cfg.WebGain));
            otherSlider.SetValueSilent((int)Math.Round(cfg.OtherGain));
            monitorCheck.Checked = cfg.MonitorEnglish;
            if (autoStartCheck != null)
                autoStartCheck.Checked = AutoStartManager.IsEnabled(new RegistryRunStore(), AutoStartManager.CurrentExePath());
            if (autoUpdateCheck != null) autoUpdateCheck.Checked = cfg.AutoUpdate;
            webWarnLabel.Text = cfg.WebOnByMode[(int)cfg.Mode] ? "⚠ 网页声正在发给对方" : "";
            if (myHintLabel != null)
                myHintLabel.Text = cfg.Mode == VoiceMode.Translate ? "翻译模式下是合成的英语" : "正常模式下是你的麦克风原声";
            connLabel.Text = vm.Available ? "● Voicemeeter 已连接" : "● Voicemeeter 未连接";
            connLabel.ForeColor = vm.Available ? Color.FromArgb(80, 220, 150) : Color.FromArgb(255, 120, 120);
            deviceLabel.Text = "麦克风：" + (string.IsNullOrEmpty(cfg.MicName) ? "未设置" : cfg.MicName) +
                               "　·　耳机：" + (string.IsNullOrEmpty(cfg.SpeakerName) ? "未设置" : cfg.SpeakerName);
            updating = false;
        }
        private void SaveAndApply() { SaveAndApply(false, false); }
        private void SaveAndApply(bool checkA1) { SaveAndApply(checkA1, false); }
        private void SaveAndApply(bool checkA1, bool forceA1)
        {
            cfg.Save();
            RefreshUi();
            if (!vm.Available)
            {
                SetStatus("还没连上 Voicemeeter：" + vm.LastError, true);
                return;
            }
            // A1 先修复（可能重启引擎），再应用模式参数，整套状态不残留
            A1Result a1 = checkA1 ? CheckA1(forceA1) : null;
            string a1Note = a1 != null && a1.ShouldNotify ? a1.Message : "";
            bool a1Warn = a1 != null && a1.ShouldNotify && A1Level(a1) == StatusLevel.Warning;
            var controls = cfg.ToControls();
            List<string> failed = ModeApplier.Apply(vm, cfg.Mode, controls);
            string muteNote = "";
            {
                string exe = string.IsNullOrEmpty(cfg.TranslatorExe) ? TranslatorProcess.DefaultExe : cfg.TranslatorExe;
                bool mute = cfg.Mode != VoiceMode.Translate;
                int hit = CoreAudio.SetProcessMute(exe, mute);
                if (hit == 0 && cfg.Mode == VoiceMode.Translate && TranslatorProcess.FindRunningExeName() == null)
                    muteNote = "（请先打开 SpeechTranslate，它打开后自动生效）";
                else if (hit < 0) muteNote = "（SpeechTranslate 进程静音失败，请手动暂停它）";
            }
            // 按软件指派：桌面 WhatsApp/Teams 输出恒 AUX；Chrome/Edge 翻译模式 AUX、正常/共享回 Voicemeeter Input。
            // 只在模式变化（或刚打开软件/向导后）执行一次。
            // 整套切换：Voicemeeter 路由（上面）+ SpeechTranslate 静音/解除（上面）+ WhatsApp/Chrome/Edge/Teams 指派（这里）
            string routingNote = "";
            bool routingFailed = false;
            if ((int)cfg.Mode != lastRoutingMode)
            {
                lastRoutingMode = (int)cfg.Mode;
                AppAudioRouting.TickResult tick = MonitorTick(false); // A1 上面已查过，不重复枚举
                var notes = new List<string>();
                foreach (AppAudioRouting.GroupState gs in tick.Groups)
                {
                    if (gs.State == AppAudioRouting.AssignState.WaitingApp)
                        notes.Add(AppAudioRouting.GroupLabel(gs.Group) + "没打开，打开后自动配置");
                    else if (gs.State == AppAudioRouting.AssignState.WaitingSession)
                        notes.Add(AppAudioRouting.GroupLabel(gs.Group) + "开始播放/通话后自动配置");
                    else if (gs.State == AppAudioRouting.AssignState.FailedRetry)
                    { notes.Add(AppAudioRouting.GroupLabel(gs.Group) + "自动配置失败，正在自动重试"); routingFailed = true; }
                }
                if (notes.Count > 0) routingNote = "（" + string.Join("；", notes.ToArray()) + "）";
            }
            if (failed.Count == 0)
                SetStatus((a1Note.Length > 0 ? a1Note + " " : "") +
                    "✔ 已切换到" + ModeLogic.ModeName(cfg.Mode) + "，" + ModeLogic.Describe(cfg.Mode, controls) + muteNote + routingNote,
                    routingFailed || muteNote.Length > 0 || a1Warn ? StatusLevel.Warning : StatusLevel.Success);
            else
            {
                SetStatus("有 " + failed.Count + " 项没生效：" + string.Join("；", failed.ToArray()) + "。点「声音异常？点此重置」后重试。", true);
                Log.Write("模式应用失败项: " + string.Join(" | ", failed.ToArray()));
            }
            Log.Write("应用模式 " + cfg.Mode + " WebOn=" + controls.WebOn + " 失败项=" + failed.Count);
        }
        private void SetStatus(string text, bool isError)
        {
            SetStatus(text, isError ? StatusLevel.Error : StatusLevel.Success);
        }
        // 成功绿 / 警告黄 / 失败红；面板高度按文字自适应换行，绝不截断
        private void SetStatus(string text, StatusLevel level)
        {
            statusLabel.Text = text;
            if (level == StatusLevel.Error)
            {
                statusPanel.BackColor = Color.FromArgb(70, 26, 26);
                statusLabel.ForeColor = Color.FromArgb(255, 170, 170);
            }
            else if (level == StatusLevel.Warning)
            {
                statusPanel.BackColor = Color.FromArgb(74, 58, 16);
                statusLabel.ForeColor = Color.FromArgb(255, 214, 130);
            }
            else
            {
                statusPanel.BackColor = Color.FromArgb(16, 54, 34);
                statusLabel.ForeColor = Color.FromArgb(140, 240, 180);
            }
            int textWidth = statusPanel.Width - statusLabel.Padding.Horizontal;
            Size measured = TextRenderer.MeasureText(text, statusLabel.Font,
                new Size(textWidth, int.MaxValue), TextFormatFlags.WordBreak);
            int height = Math.Max(statusBaseHeight, Math.Min(measured.Height + 16, 150));
            statusPanel.Height = height;
            deviceLabel.Location = new Point(28, statusBaseY + height + 12);
            AutoScrollMinSize = new Size(640, formBaseHeight + (height - statusBaseHeight) + 28);
        }

        // ---- 托盘常驻 + 开机自启 + 应用监测 ----
        private void SetupTray()
        {
            trayIcon = new NotifyIcon();
            try
            {
                trayIcon.Icon = AppIcon.Get();
            }
            catch { trayIcon.Icon = SystemIcons.Application; }
            trayIcon.Text = "一键声音模式（常驻自动指派中）";
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开主界面", null, (s, e) => ShowFromTray());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("翻译模式", null, (s, e) => SwitchMode(VoiceMode.Translate));
            menu.Items.Add("正常模式", null, (s, e) => SwitchMode(VoiceMode.Normal));
            menu.Items.Add("正常模式+共享网页声", null, (s, e) => SwitchMode(VoiceMode.Share));
            menu.Items.Add(new ToolStripSeparator());
            trayAutoStartItem = new ToolStripMenuItem("开机自动启动");
            trayAutoStartItem.CheckOnClick = true;
            trayAutoStartItem.Checked = AutoStartManager.IsEnabled(new RegistryRunStore(), AutoStartManager.CurrentExePath());
            trayAutoStartItem.Click += (s, e) => SetAutoStart(trayAutoStartItem.Checked);
            menu.Items.Add(trayAutoStartItem);
            trayAutoUpdateItem = new ToolStripMenuItem("自动更新");
            trayAutoUpdateItem.CheckOnClick = true;
            trayAutoUpdateItem.Checked = cfg.AutoUpdate;
            trayAutoUpdateItem.Click += (s, e) => SetAutoUpdate(trayAutoUpdateItem.Checked);
            menu.Items.Add(trayAutoUpdateItem);
            menu.Items.Add("检查更新（当前 " + AutoUpdater.DisplayVersion + "）", null, (s, e) => CheckUpdate(true));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, (s, e) => { exiting = true; Close(); });
            trayIcon.ContextMenuStrip = menu;
            trayIcon.DoubleClick += (s, e) => ShowFromTray();
            trayIcon.Visible = true;
        }
        private void HideToTray(bool balloon)
        {
            Hide();
            if (balloon && !trayBalloonShown && trayIcon != null)
            {
                trayBalloonShown = true;
                try
                {
                    trayIcon.ShowBalloonTip(3000, "一键声音模式",
                        "已收进托盘，WhatsApp/Chrome/Edge/Teams 打开后会自动配置。右键托盘图标可退出。",
                        ToolTipIcon.Info);
                }
                catch { }
            }
        }
        private void ShowFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }
        private void SetAutoStart(bool enable)
        {
            bool ok = AutoStartManager.SetEnabled(new RegistryRunStore(), AutoStartManager.CurrentExePath(), enable);
            cfg.AutoStart = enable;
            cfg.Save();
            updating = true;
            if (autoStartCheck != null) autoStartCheck.Checked = enable && ok;
            if (trayAutoStartItem != null) trayAutoStartItem.Checked = enable && ok;
            updating = false;
            SetStatus(ok
                ? (enable ? "✔ 已设开机自动启动，开机后自动进托盘常驻指派。" : "已取消开机自动启动。")
                : "开机自动启动设置失败，请看日志。", !ok);
        }
        private void SetAutoUpdate(bool enable)
        {
            cfg.AutoUpdate = enable;
            cfg.Save();
            updating = true;
            if (autoUpdateCheck != null) autoUpdateCheck.Checked = enable;
            if (trayAutoUpdateItem != null) trayAutoUpdateItem.Checked = enable;
            updating = false;
            SetStatus(enable ? "✔ 已开自动更新：每天检查 GitHub 新版，自动下载校验替换重启。"
                             : "已关自动更新。需要时点「检查更新」手动查。", false);
            if (enable) CheckUpdate(false);
        }
        // 检查更新：后台线程拉清单/下载校验，回 UI 线程提示与替换重启。
        // manual=false 是自动检查：没新版/无网络不打扰；有新版直接更新。
        private void CheckUpdate(bool manual)
        {
            if (updateChecking) { if (manual) SetStatus("正在检查更新，请稍等…", false); return; }
            updateChecking = true;
            if (manual) SetStatus("正在检查更新（当前 " + AutoUpdater.DisplayVersion + "）…", false);
            var thread = new Thread(() =>
            {
                AutoUpdater.CheckResult result = AutoUpdater.CheckForUpdate();
                cfg.LastUpdateCheckTicks = DateTime.UtcNow.Ticks;
                cfg.Save();
                string downloaded = null;
                string downloadMessage = "";
                if (result.HasUpdate)
                    downloaded = AutoUpdater.DownloadAndVerify(result.Manifest, out downloadMessage);
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        updateChecking = false;
                        if (!result.HasUpdate)
                        {
                            if (manual)
                                SetStatus(result.Message, result.NetworkFailed ? StatusLevel.Warning : StatusLevel.Success);
                            return;
                        }
                        if (downloaded == null)
                        {
                            SetStatus("发现新版 v" + result.Manifest.Version + "，但" + downloadMessage,
                                StatusLevel.Warning);
                            return;
                        }
                        // 更新重启后恢复原模式与配置（配置已存盘）；托盘隐藏时重启也进托盘
                        cfg.Save();
                        string restartArgs = "--updated " + result.Manifest.Version + (Visible ? "" : " --tray");
                        string launchMessage;
                        if (AutoUpdater.LaunchUpdater(downloaded, restartArgs, out launchMessage))
                        {
                            SetStatus("✔ 新版 v" + result.Manifest.Version +
                                " 已下载校验通过，软件马上重启完成更新，原模式自动恢复。", false);
                            Log.Write("自动更新：退出等待替换到 v" + result.Manifest.Version);
                            var t = new System.Windows.Forms.Timer { Interval = 1200 };
                            t.Tick += (s2, e2) => { t.Stop(); exiting = true; Close(); };
                            t.Start();
                        }
                        else
                            SetStatus(launchMessage, StatusLevel.Warning);
                    }));
                }
                catch (Exception ex) { updateChecking = false; Log.Write("自动更新回调失败: " + ex.Message); }
            });
            thread.IsBackground = true;
            thread.Start();
        }
        private void StartMonitor()
        {
            monitorTimer = new System.Windows.Forms.Timer { Interval = 2500 };
            monitorTimer.Tick += (s, e) => MonitorTick();
            monitorTimer.Start();
            Log.Write("常驻监测已启动（WhatsApp/Chrome/Edge/Teams，2.5 秒一轮）");
        }
        // 一轮监测：枚举应用进程 -> 有未指派的才枚举音频会话 -> 状态机指派/重试。
        // SpeechTranslate 刚打开时也立刻按当前模式静音/解除，整套状态不残留。
        private AppAudioRouting.TickResult MonitorTick() { return MonitorTick(true); }
        private AppAudioRouting.TickResult MonitorTick(bool checkA1)
        {
            // 常驻期间每天检查一次更新（无网络静默）
            if (cfg.AutoUpdate && !updateChecking && AutoUpdater.CheckDue(
                    cfg.LastUpdateCheckTicks > 0 ? new DateTime(cfg.LastUpdateCheckTicks, DateTimeKind.Utc) : DateTime.MinValue,
                    DateTime.UtcNow))
                CheckUpdate(false);
            bool translatorRunning;
            var pidsByGroup = AppAudioRouting.CollectAppPids(out translatorRunning);
            if (translatorWasRunning == null || translatorWasRunning.Value != translatorRunning)
            {
                translatorWasRunning = translatorRunning;
                if (translatorRunning)
                {
                    bool mute = cfg.Mode != VoiceMode.Translate;
                    int hit = CoreAudio.SetProcessMute(
                        string.IsNullOrEmpty(cfg.TranslatorExe) ? TranslatorProcess.DefaultExe : cfg.TranslatorExe, mute);
                    Log.Write("监测到 SpeechTranslate 打开，按" + ModeLogic.ModeName(cfg.Mode) +
                              (mute ? " 静音" : " 解除静音") + "，命中会话 " + hit);
                }
            }
            HashSet<int> sessionPids = appMonitor.NeedsSessionCheck(cfg.Mode, pidsByGroup)
                ? CoreAudio.SessionProcessIds() : new HashSet<int>();
            AppAudioRouting.TickResult tick = appMonitor.Tick(cfg.Mode, pidsByGroup, sessionPids,
                (g, pid, m) => AppAudioRouting.AssignPid(g, pid, m));
            foreach (string ev in tick.Events)
            {
                Log.Write("常驻监测：" + ev);
                if (Visible)
                    SetStatus(ev, ev.StartsWith("⚠") ? StatusLevel.Warning : StatusLevel.Success);
            }
            // A1 输出失效常驻检测：修复器内节流/退避/只提示一次，不会每 2.5 秒反复重启引擎
            if (checkA1 && vm.Available)
            {
                A1Result a1 = CheckA1(false);
                if (a1 != null && a1.ShouldNotify)
                {
                    if (Visible) SetStatus(a1.Message, A1Level(a1));
                    else if ((a1.Action == A1Action.NeedsUser || a1.Action == A1Action.Failed) && trayIcon != null)
                    {
                        try { trayIcon.ShowBalloonTip(5000, "一键声音模式", a1.Message, ToolTipIcon.Warning); }
                        catch { }
                    }
                }
            }
            return tick;
        }
        private void OpenWizard() { OpenWizard(false); }
        private void OpenWizard(bool resumeConfigure)
        {
            using (var wiz = new WizardForm(vm, cfg, resumeConfigure)) wiz.ShowDialog(this);
            RefreshUi();
            lastRoutingMode = -1; // 向导后重新指派一次（WhatsApp/浏览器可能刚打开）
            if (vm.Available && cfg.WizardDone) SaveAndApply(true);
            else if (!vm.Available) SetStatus("还没连上 Voicemeeter：" + vm.LastError, true);
        }
    }

    public class ChecklistForm : Form
    {
        private readonly IVoicemeeterClient vm;
        private Label levelLabel;
        private System.Windows.Forms.Timer timer;
        public ChecklistForm(IVoicemeeterClient vm)
        {
            this.vm = vm;
            Text = "使用清单（只设一次）";
            ClientSize = new Size(660, 640);
            UiTheme.StyleForm(this);
            AppIcon.Apply(this);
            WindowFit.Apply(this, new Size(660, 640), new Size(420, 440), 0, 0, 0, 0);

            var layout = UiTheme.MakeColumnLayout();
            Controls.Add(layout);
            UiTheme.AddRow(layout, UiTheme.MakeLabel("使用清单（只设一次）", 17f, true, Color.White), 40);
            var text = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 6),
                BackColor = UiTheme.Card, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
                Font = UiTheme.Font(11.5f, false),
                Text =
                "1. 戴耳机。外放的话，声音会被麦克风收回去，SpeechTranslate 会自己翻译自己。\r\n\r\n" +
                "2. SpeechTranslate 全部设置：在「设备设置」点一键配置会自动检测并核对设好四项设备和语音识别/文字翻译/TTS类型，写完读回逐项打勾；没改成功再手动这样选：\r\n" +
                "   麦克风 = 你的真麦克风\r\n" +
                "   扬声器 = 你的耳机\r\n" +
                "   Messenger 输入设备 = Line 1 (Virtual Audio Cable)\r\n" +
                "   Messenger 输出设备 = Voicemeeter Out B2\r\n\r\n" +
                "3. WhatsApp、Teams 与浏览器声音由本软件自动指派，不用你设：\r\n" +
                "   桌面 WhatsApp / Microsoft Teams：输出永远指 Voicemeeter AUX Input，输入指 Out B1，两个模式都一样。\r\n" +
                "   Teams 里面设备名对不上不用管，本软件按端点自动指派，不用在 Teams 里选。\r\n" +
                "   Chrome/Edge：翻译模式输出指 AUX（网页版 WhatsApp 对方声音进翻译软件）；\r\n" +
                "   正常模式输出指 Voicemeeter Input（网页声音走网页路，开「网页声音给对方」开关即共享）；输入指 Out B1。\r\n" +
                "   切模式时整套自动跟着切（Voicemeeter 路由、指派、翻译软件静音/解除一起切）。\r\n" +
                "   本软件常驻托盘监测：WhatsApp/Chrome/Edge/Teams 没打开也没关系，打开或开始通话后自动配置，\r\n" +
                "   失败会自动重试，你不用去音量合成器手动改。勾上「开机自动启动」后开机自动常驻。\r\n\r\n" +
                "4. 共享网页声音给 WhatsApp 对方时：用桌面 WhatsApp 通话 + Chrome 放网页。\r\n" +
                "   同一个浏览器里通话和网页声没法分开。Teams 已自动指派；其他会议软件手动这样选：\r\n" +
                "   麦克风 = Voicemeeter Out B1，扬声器 = Voicemeeter AUX Input。\r\n" +
                "   自动指派失败时软件会自动重试并在状态条写明原因，一般不用你动手。\r\n\r\n" +
                "5. Windows 默认设备：输出 Voicemeeter Input，输入 Voicemeeter Out B1。\r\n" +
                "   在「设备设置」里点一键配置会自动设好，也可以手动改。\r\n\r\n" +
                "6. 切换模式用主界面两个按钮，或快捷键 Ctrl+Alt+1/2。共享网页声音不用切模式，正常模式打开「网页声音给对方」开关即可。\r\n" +
                "   临时关麦、关网页声，用下面三组开关，不用切模式。"
            };
            UiTheme.AddRow(layout, text, 380);
            levelLabel = UiTheme.MakeLabel("对方声音检测：让对方说话，或在会议软件里点测试扬声器，这里会显示有没有收到信号。", 11.5f, false, UiTheme.Muted);
            UiTheme.AddRow(layout, levelLabel, 52);
            var close = UiTheme.MakeButton("关闭", true, false, 12f);
            close.Click += (sender, e) => Close();
            UiTheme.AddRow(layout, close, 52);
            timer = new System.Windows.Forms.Timer { Interval = 300 };
            timer.Tick += (sender, e) =>
            {
                if (!vm.Available) { levelLabel.Text = "对方声音检测：Voicemeeter 没连上，无法检测。"; levelLabel.ForeColor = UiTheme.ErrorText; return; }
                float level = vm.Strip4Level();
                if (level > -60)
                {
                    levelLabel.Text = "✔ 已收到对方声音信号（" + level.ToString("0") + " dB），会议扬声器设置正确。";
                    levelLabel.ForeColor = UiTheme.GreenText;
                }
                else
                {
                    levelLabel.Text = "对方声音检测：还没收到信号。让对方说话，或在会议软件里点测试扬声器。";
                    levelLabel.ForeColor = UiTheme.Muted;
                }
            };
            timer.Start();
            FormClosed += (sender, e) => timer.Stop();
        }
    }
}

namespace VoiceModeSwitcher
{
    public class WizardForm : Form
    {
        private readonly IVoicemeeterClient vm;
        private readonly AppConfig cfg;
        private Label detectLabel, translatorLabel;
        private RichTextBox resultBox;
        private ComboBox micCombo, speakerCombo;
        private List<DeviceInfo> micCandidates = new List<DeviceInfo>();
        private List<DeviceInfo> speakerCandidates = new List<DeviceInfo>();
        private bool pendingDeviceConfirmation;
        private string pendingMicName = "", pendingSpeakerName = "";
        private readonly bool resumeConfigure;
        private readonly A1OutputRepairer a1Repairer = new A1OutputRepairer();

        public WizardForm(IVoicemeeterClient vm, AppConfig cfg) : this(vm, cfg, false) { }
        public WizardForm(IVoicemeeterClient vm, AppConfig cfg, bool resumeConfigure)
        {
            this.vm = vm; this.cfg = cfg; this.resumeConfigure = resumeConfigure;
            Text = "设备设置（只设一次）";
            ClientSize = new Size(700, 820);
            UiTheme.StyleForm(this);
            AppIcon.Apply(this);
            WindowFit.Apply(this, new Size(700, 820), new Size(440, 480), cfg.WizardWinX, cfg.WizardWinY, cfg.WizardWinW, cfg.WizardWinH);
            ResizeEnd += (s, e) => RememberWizardBounds();
            Move += (s, e) => { if (WindowState == FormWindowState.Normal && Visible) RememberWizardBounds(false); };
            FormClosing += (s, e) => RememberWizardBounds();

            var layout = UiTheme.MakeColumnLayout();
            Controls.Add(layout);

            UiTheme.AddRow(layout, UiTheme.MakeLabel("设备设置（只设一次）", 19f, true, Color.White), 44);
            UiTheme.AddRow(layout, UiTheme.MakeLabel("点下面的一键配置，麦克风、耳机、系统默认设备全部自动设好；想自己选的，在下面下拉框里改。必须戴耳机，外放会回环。", 11.5f, false, UiTheme.Muted), 52);

            var oneClickBtn = UiTheme.MakeButton("一键配置（推荐）", true, false, 16f);
            oneClickBtn.Click += (s, e) => OneClickConfigure();
            UiTheme.AddRow(layout, oneClickBtn, 68);

            detectLabel = UiTheme.MakeLabel("正在检查…", 11.5f, false, UiTheme.Muted);
            UiTheme.AddRow(layout, detectLabel, 86);
            translatorLabel = UiTheme.MakeLabel("", 11.5f, false, UiTheme.Muted);
            UiTheme.AddRow(layout, translatorLabel, 32);
            var autoTranslatorBtn = UiTheme.MakeButton("自动设置 SpeechTranslate（改它的配置文件）", false, false, 12f);
            autoTranslatorBtn.Click += (s, e) => AutoConfigureTranslatorStandalone();
            var learnBtn = UiTheme.MakeButton("学习翻译软件配置位置", false, false, 12f);
            learnBtn.Click += (s, e) => LearnTranslatorConfig();
            UiTheme.AddRow(layout, UiTheme.MakeButtonRow(autoTranslatorBtn, learnBtn), 52);
            var selfCheckBtn = UiTheme.MakeButton("一键自检诊断", false, false, 12f);
            selfCheckBtn.Click += (s, e) => SelfCheckDiagnostic();
            var diagBtn = UiTheme.MakeButton("一键导出诊断包", false, false, 12f);
            diagBtn.Click += (s, e) => ExportDiagnosticPackage();
            UiTheme.AddRow(layout, UiTheme.MakeButtonRow(selfCheckBtn, diagBtn), 44);
            var restoreEpBtn = UiTheme.MakeButton("恢复被禁用的声音设备", false, false, 12f);
            restoreEpBtn.Click += (s, e) => RestoreDisabledEndpoints();
            UiTheme.AddRow(layout, restoreEpBtn, 44);

            UiTheme.AddRow(layout, UiTheme.MakeLabel("手动选择（改完点「应用手动选择」生效）", 13.5f, true, Color.White), 36);
            UiTheme.AddRow(layout, UiTheme.MakeLabel("麦克风", 11.5f, false, UiTheme.Muted), 28);
            micCombo = UiTheme.MakeCombo();
            UiTheme.AddRow(layout, micCombo, 44);
            UiTheme.AddRow(layout, UiTheme.MakeLabel("耳机 / 音箱（优先选耳机，显示器音箱会外放回环）", 11.5f, false, UiTheme.Muted), 28);
            speakerCombo = UiTheme.MakeCombo();
            UiTheme.AddRow(layout, speakerCombo, 44);
            var testMicBtn = UiTheme.MakeButton("🎤 测试麦克风（说一句话）", false, false, 12.5f);
            testMicBtn.Click += (s, e) => TestMicrophone();
            var testSpkBtn = UiTheme.MakeButton("🔊 播放耳机测试音", false, false, 12.5f);
            testSpkBtn.Click += (s, e) => TestHeadphone();
            UiTheme.AddRow(layout, UiTheme.MakeButtonRow(testMicBtn, testSpkBtn), 56);

            var applyBtn = UiTheme.MakeButton("应用手动选择", false, false, 12f);
            applyBtn.Click += (s, e) => ApplyManual();
            var restoreBtn = UiTheme.MakeButton("恢复原默认设备", false, false, 12f);
            restoreBtn.Click += (s, e) => RestoreWindowsDefaults();
            UiTheme.AddRow(layout, UiTheme.MakeButtonRow(applyBtn, restoreBtn), 56);

            var dlVm = UiTheme.MakeButton("下载 Voicemeeter Banana", false, false, 11.5f);
            dlVm.Click += (s, e) => OpenUrl("https://voicemeeter.com/");
            var dlCable = UiTheme.MakeButton("下载 VB-Cable（Line 1）", false, false, 11.5f);
            dlCable.Click += (s, e) => OpenUrl("https://vb-audio.com/Cable/");
            UiTheme.AddRow(layout, UiTheme.MakeButtonRow(dlVm, dlCable), 52);

            // 结果区逐行配色：成功绿、警告黄、失败红，不再整片红字吓人
            resultBox = new RichTextBox
            {
                Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None,
                BackColor = UiTheme.Bg, ForeColor = UiTheme.GreenText,
                Font = UiTheme.Font(11.5f, false), ScrollBars = RichTextBoxScrollBars.None,
                WordWrap = true, TabStop = false
            };
            UiTheme.AddRow(layout, resultBox, 0);

            var closeBtn = UiTheme.MakeButton("完成", true, false, 13f);
            closeBtn.Click += (s, e) => Close();
            UiTheme.AddRow(layout, closeBtn, 56);
            WindowFit.ApplyScale(this, new Size(700, 820));

            Load += (s, e) =>
            {
                RefreshAll();
                if (resumeConfigure)
                {
                    SetResult("✔ 电脑重启后自动继续配置，不用你再操作，正在一键配置…", false);
                    var t = new System.Windows.Forms.Timer { Interval = 800 };
                    t.Tick += (s2, e2) => { t.Stop(); OneClickConfigure(); };
                    t.Start();
                }
            };
        }

        private void OpenUrl(string url)
        {
            try { Process.Start(url); } catch (Exception ex) { SetResult("打开网页失败：" + ex.Message, true); }
        }
        private void SetResult(string text, bool isError)
        {
            resultBox.Clear();
            string[] lines = (text ?? "").Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
            foreach (string line in lines)
            {
                string t = line.TrimStart();
                Color color = t.StartsWith("✔") ? UiTheme.GreenText
                    : t.StartsWith("⚠") ? UiTheme.WarnText
                    : t.StartsWith("✘") ? UiTheme.ErrorText
                    : Color.FromArgb(210, 225, 238);
                resultBox.SelectionStart = resultBox.TextLength;
                resultBox.SelectionColor = color;
                resultBox.AppendText(line + "\r\n");
            }
            // 高度按内容自适应，避免截断
            int height = 0;
            using (Graphics g = resultBox.CreateGraphics())
            {
                foreach (string line in lines)
                {
                    SizeF sz = g.MeasureString(line.Length == 0 ? " " : line, resultBox.Font,
                        Math.Max(200, resultBox.Width - 8));
                    height += (int)Math.Ceiling(sz.Height);
                }
            }
            resultBox.Height = Math.Max(40, height + 12);
        }

        // 诊断学习：快照候选文件哈希/修改时间，用户在 SpeechTranslate 改一项点确定，
        // 检测哪个文件变了，锁定真实配置文件保存，以后一键配置直接改它。
        private void LearnTranslatorConfig()
        {
            try
            {
                var before = SpeechTranslateConfig.SnapshotCandidates();
                Log.Write("诊断学习开始，候选文件 " + before.Count + " 份");
                DialogResult r = MessageBox.Show(this,
                    "请打开 SpeechTranslate，进设置随便改一项（比如 TTS 语速），点「确定」保存。\r\n\r\n" +
                    "改完回到这里点「确定」，软件会检测哪个配置文件变了，锁定它以后直接改。\r\n" +
                    "点「取消」放弃学习。",
                    "学习翻译软件配置位置", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
                if (r != DialogResult.OK) { SetResult("⚠ 已取消学习配置位置。", false); return; }
                var after = SpeechTranslateConfig.SnapshotCandidates();
                var changed = SpeechTranslateConfig.DiffSnapshots(before, after);
                Log.Write("诊断学习检测到变化文件 " + changed.Count + " 份：");
                foreach (string f in changed) Log.Write("  变化：" + f);
                string picked = SpeechTranslateConfig.PickLearnedConfig(changed);
                if (picked == null)
                {
                    SetResult("⚠ 没检测到明确变化的配置文件，没有锁定。\r\n" +
                        "请确认在 SpeechTranslate 改了设置并点了「确定」，再点一次「学习翻译软件配置位置」；" +
                        "变化文件已写进日志，可点「导出诊断日志」发给我们。", false);
                    return;
                }
                cfg.TranslatorConfigPath = picked;
                cfg.Save();
                Log.Write("诊断学习锁定真实配置文件：" + picked);
                SetResult("✔ 已锁定翻译软件真实配置文件，以后一键配置直接改它：\r\n" + picked, false);
            }
            catch (Exception ex)
            {
                Log.Write("诊断学习失败: " + ex.Message);
                SetResult("⚠ 学习配置位置没成功：" + ex.Message, false);
            }
        }
        // 导出诊断日志：打开日志所在文件夹并选中日志文件，路径复制到剪贴板，用户可直接发给我们
        private void ExportDiagnosticLog()
        {
            try
            {
                Log.Write("用户导出诊断日志 v2.1");
                string path = Log.LogPath;
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    SetResult("⚠ 还没有日志文件，先点一次一键配置再导出。", false);
                    return;
                }
                try { Clipboard.SetText(path); } catch { }
                try { Process.Start("explorer.exe", "/select,\"" + path + "\""); }
                catch { Process.Start(Path.GetDirectoryName(path)); }
                SetResult("✔ 诊断日志已打开所在文件夹，路径也复制好了：\r\n" + path +
                          "\r\n把这个日志文件发给我们就能排查。", false);
            }
            catch (Exception ex)
            {
                Log.Write("导出诊断日志失败: " + ex.Message);
                SetResult("⚠ 打开日志文件夹没成功，日志路径是：" + (Log.LogPath ?? "(无)"), false);
            }
        }

        private List<DeviceInfo> EndpointCandidates(int flow)
        {
            var list = new List<DeviceInfo>();
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(flow))
                if (!DeviceMatcher.IsVirtual(e.FriendlyName))
                    list.Add(new DeviceInfo { Name = e.FriendlyName, HardwareId = e.Id, Type = 3, IsInput = flow == CoreAudio.ECapture });
            return DeviceMatcher.RealCandidates(list);
        }
        private ComponentSetup.Preflight BuildPreflightNow()
        {
            var vcheck = CheckVirtualEndpoints();
            var mics = micCandidates.Count > 0 ? micCandidates : EndpointCandidates(CoreAudio.ECapture);
            var spks = speakerCandidates.Count > 0 ? speakerCandidates : EndpointCandidates(CoreAudio.ERender);
            bool hasHeadphone = false;
            foreach (DeviceInfo d in spks) if (DeviceMatcher.IsHeadphone(d.Name)) hasHeadphone = true;
            return ComponentSetup.BuildPreflight(
                vm.Available, vcheck.Line1, ComponentSetup.SpeechTranslateInstalled(),
                ComponentSetup.WhatsAppInstalled(), ComponentSetup.ChromeInstalled(),
                ComponentSetup.EdgeInstalled(), mics.Count, spks.Count, hasHeadphone,
                ComponentSetup.TeamsInstalled());
        }
        // 缺 Banana/Line 1 时一键从 VB-Audio 官方站下载并管理员引导安装；保存进度+开机自启，重启后自动续跑。
        private bool InstallMissingComponents(ComponentSetup.Preflight preflight, List<string> lines)
        {
            var missing = new List<string>();
            if (!preflight.Banana) missing.Add("Voicemeeter Banana");
            if (!preflight.Line1) missing.Add("VB-CABLE Line 1");
            if (missing.Count == 0) return true;
            DialogResult r = MessageBox.Show(this,
                "这台电脑还缺：" + string.Join("、", missing.ToArray()) + "。\r\n\r\n" +
                "点「确定」，软件会从 VB-Audio 官方站（vb-audio.com）下载并安装，安装时会请求管理员权限，请点「是」。\r\n" +
                "驱动装完需要重启电脑，重启后软件会自动继续配置，你不用再操作。\r\n\r\n" +
                "点「取消」不自动安装，下面有手动下载按钮。",
                "一键安装缺失组件", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
            if (r != DialogResult.OK)
            {
                lines.Add("⚠ 你取消了自动安装。缺 " + string.Join("、", missing.ToArray()) +
                          " 时翻译路接不上；可以点下面手动下载按钮从 VB-Audio 官方站下载，装完重启再点一键配置。");
                return false;
            }
            var state = new ComponentSetup.InstallState
            {
                Stage = "installing",
                PendingBanana = !preflight.Banana,
                PendingLine1 = !preflight.Line1,
                CreatedUtc = DateTime.UtcNow.ToString("o")
            };
            state.Save();
            // 重启后自动继续：临时开开机自启（用户之后可在主界面关掉）
            AutoStartManager.SetEnabled(new RegistryRunStore(), AutoStartManager.CurrentExePath(), true);
            cfg.AutoStart = true; cfg.Save();
            bool allInstalled = true;
            if (!preflight.Banana)
            {
                string msg; bool ok = ComponentSetup.DownloadAndInstall(true, out msg);
                lines.Add((ok ? "✔ " : "✘ ") + msg);
                if (!ok) allInstalled = false;
            }
            if (!preflight.Line1)
            {
                string msg; bool ok = ComponentSetup.DownloadAndInstall(false, out msg);
                lines.Add((ok ? "✔ " : "✘ ") + msg);
                if (!ok) allInstalled = false;
            }
            if (!allInstalled)
            {
                lines.Add("⚠ 有组件没装上，软件没有假装装好。请按上面提示重试，或点手动下载按钮；" +
                          "实在不行点「一键导出诊断包」把诊断包发给我们排查。");
                return false;
            }
            state.Stage = "waiting-reboot";
            state.Save();
            DialogResult reboot = MessageBox.Show(this,
                "组件装好了，驱动需要重启电脑才生效。\r\n\r\n" +
                "点「确定」现在重启，重启后软件会自动继续一键配置。\r\n" +
                "点「取消」稍后自己重启，重启后打开本软件也会自动继续。",
                "需要重启电脑", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
            if (reboot == DialogResult.OK)
            {
                Log.Write("用户确认立即重启以完成驱动安装");
                try { Process.Start("shutdown.exe", "/r /t 5 /c \"一键声音模式：驱动安装完成，重启后自动继续配置\""); }
                catch (Exception ex) { Log.Write("发起重启失败: " + ex.Message); }
                lines.Add("✔ 正在重启电脑，重启后软件会自动继续配置。");
            }
            else lines.Add("✔ 已保存进度。请重启电脑，重启后打开本软件会自动继续配置。");
            return false; // 本轮停在这里，重启续跑
        }
        // 麦克风实测：提示说一句话，同时测所有候选麦克风峰值，哪台有信号一目了然。
        private void TestMicrophone()
        {
            if (micCandidates.Count == 0) RefreshAll();
            if (micCandidates.Count == 0)
            { SetResult("✘ 没检测到麦克风。请插好麦克风/耳麦，再点「测试麦克风」。", true); return; }
            string selected = micCombo.SelectedIndex >= 0 && micCombo.SelectedIndex < micCandidates.Count
                ? micCandidates[micCombo.SelectedIndex].Name : micCandidates[0].Name;
            MessageBox.Show(this,
                "点「确定」后，请对着麦克风大声说一句话（比如数 1、2、3），说 3 秒。\r\n软件会看哪台麦克风有信号。",
                "测试麦克风", MessageBoxButtons.OK, MessageBoxIcon.Information);
            var peaks = new List<DeviceTest.MicPeak>();
            foreach (DeviceInfo d in micCandidates) peaks.Add(new DeviceTest.MicPeak { Name = d.Name, Peak = 0 });
            DateTime until = DateTime.Now.AddSeconds(3);
            while (DateTime.Now < until)
            {
                foreach (DeviceTest.MicPeak p in peaks)
                {
                    float peak = CoreAudio.MicPeak(p.Name);
                    if (peak > p.Peak) p.Peak = peak;
                }
                Application.DoEvents();
                Thread.Sleep(80);
            }
            var lines = new List<string>();
            foreach (DeviceTest.MicPeak p in peaks)
                lines.Add((p.Peak >= 0.02f ? "✔ " : "⚠ ") + p.Name + " 信号峰值 " +
                          (p.Peak < 0 ? "读不到" : p.Peak.ToString("0.00", CultureInfo.InvariantCulture)));
            string decision = DeviceTest.DecideMicTest(selected, peaks);
            if (decision == "selected-ok")
            {
                DeviceInfo chosen = micCandidates[micCombo.SelectedIndex];
                cfg.MicName = chosen.Name; cfg.MicHardwareId = chosen.HardwareId; cfg.Save();
                HighlightDeviceCombos(false);
                lines.Add("✔ 选中的麦克风有信号，已锁定保存，以后自动用这台。");
            }
            else if (decision.StartsWith("suggest:"))
            {
                string suggested = decision.Substring("suggest:".Length);
                for (int i = 0; i < micCandidates.Count; i++)
                    if (micCandidates[i].Name == suggested) micCombo.SelectedIndex = i;
                HighlightDeviceCombos(true);
                lines.Add("⚠ 刚才有信号的是「" + suggested + "」，已帮你选到下拉框里。" +
                          "确认无误后点「一键配置」或「应用手动选择」锁定保存。");
            }
            else
                lines.Add("⚠ 所有麦克风都没测到信号。请确认麦克风没被静音、耳麦插紧，再点「测试麦克风」大声说一句；" +
                          "还不行点「一键导出诊断包」发给我们。");
            SetResult(string.Join("\r\n", lines.ToArray()), decision == "no-signal");
            Log.Write("麦克风实测 selected=" + selected + " decision=" + decision);
        }
        // 耳机实测：播放测试音，电脑前的人点大按钮确认听到没，听到才锁定保存。
        private void TestHeadphone()
        {
            if (speakerCandidates.Count == 0) RefreshAll();
            if (speakerCandidates.Count == 0)
            { SetResult("✘ 没检测到耳机/音箱。请连上耳机，再点「播放耳机测试音」。", true); return; }
            DeviceInfo chosen = speakerCombo.SelectedIndex >= 0 && speakerCombo.SelectedIndex < speakerCandidates.Count
                ? speakerCandidates[speakerCombo.SelectedIndex] : speakerCandidates[0];
            string msg;
            bool played = CoreAudio.PlayTestTone(chosen.Name, out msg);
            if (!played)
            {
                SetResult("✘ " + msg + "。请确认耳机已连接，再试一次；还不行点「一键导出诊断包」发给我们。", true);
                return;
            }
            DialogResult heard = MessageBox.Show(this,
                msg + "。\r\n\r\n你听到「嘀」的一声了吗？\r\n点「是」锁定这台耳机；点「否」换一台再测。",
                "耳机测试音", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (heard == DialogResult.Yes)
            {
                cfg.SpeakerName = chosen.Name; cfg.SpeakerHardwareId = chosen.HardwareId; cfg.Save();
                HighlightDeviceCombos(false);
                SetResult("✔ 已确认耳机：" + chosen.Name + "，已锁定保存，以后自动用这台。", false);
            }
            else
            {
                HighlightDeviceCombos(true);
                SetResult("⚠ 没听到。请在高亮的耳机下拉框换一台，再点「播放耳机测试音」；" +
                          "都听不到请检查耳机连接和音量，或点「一键导出诊断包」发给我们。", false);
            }
            Log.Write("耳机实测 speaker=" + chosen.Name + " heard=" + (heard == DialogResult.Yes));
        }
        // 一键导出诊断包：日志 + 预检/设备评分 + 配置，打包 zip 方便对方发回排查。
        private void ExportDiagnosticPackage()
        {
            try
            {
                RefreshAll();
                var preflight = BuildPreflightNow();
                var pair = SelectCurrentPair();
                var report = new StringBuilder();
                report.AppendLine("一键声音模式诊断报告 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                foreach (string line in preflight.Lines()) report.AppendLine(line);
                report.AppendLine(DeviceMatcher.DescribeCandidates("麦克风", pair.MicCandidates, pair.Mic));
                report.AppendLine(DeviceMatcher.DescribeCandidates("耳机/音箱", pair.SpeakerCandidates, pair.Speaker));
                report.AppendLine("耳麦配对加分=" + pair.PairBonus + " 组合分差=" + pair.Margin +
                                  " 需要确认=" + pair.NeedsConfirmation);
                report.AppendLine("Voicemeeter 可用=" + vm.Available + " 错误=" + vm.LastError);
                string stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
                string zipPath = Path.Combine(AppConfig.ConfigDir, "诊断包-" + stamp + ".zip");
                Directory.CreateDirectory(AppConfig.ConfigDir);
                using (FileStream fs = new FileStream(zipPath, FileMode.Create))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    Action<string, string> addText = (name, text) =>
                    {
                        ZipArchiveEntry entry = zip.CreateEntry(name);
                        using (StreamWriter w = new StreamWriter(entry.Open(), Encoding.UTF8)) w.Write(text);
                    };
                    addText("检测结果.txt", report.ToString());
                    if (!string.IsNullOrEmpty(Log.LogPath) && File.Exists(Log.LogPath))
                    {
                        // 日志正被写入，共享读一份
                        using (FileStream logFs = new FileStream(Log.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (StreamReader reader = new StreamReader(logFs, Encoding.UTF8))
                            addText("voice-mode-switcher.log", reader.ReadToEnd());
                    }
                    if (File.Exists(AppConfig.ConfigPath))
                        addText("config.ini", File.ReadAllText(AppConfig.ConfigPath, Encoding.UTF8));
                    var state = ComponentSetup.InstallState.Load();
                    if (state != null)
                        addText("install-state.ini", "Stage=" + state.Stage + "\r\nPendingBanana=" + state.PendingBanana +
                                "\r\nPendingLine1=" + state.PendingLine1 + "\r\nCreatedUtc=" + state.CreatedUtc);
                }
                try { Clipboard.SetText(zipPath); } catch { }
                try { Process.Start("explorer.exe", "/select,\"" + zipPath + "\""); }
                catch { Process.Start(AppConfig.ConfigDir); }
                SetResult("✔ 诊断包已打包好（日志+检测结果+配置），路径已复制：\r\n" + zipPath +
                          "\r\n把这个 zip 文件发给我们就能排查，不用远程连接。", false);
                Log.Write("导出诊断包 " + zipPath);
            }
            catch (Exception ex)
            {
                Log.Write("导出诊断包失败: " + ex);
                SetResult("⚠ 诊断包没打包成功：" + ex.Message + "。日志在 " + (Log.LogPath ?? AppConfig.ConfigDir), false);
            }
        }
        private void LogDevices(string title, List<DeviceInfo> devices)
        {
            Log.Write(title + " 共 " + devices.Count + " 个：");
            foreach (DeviceInfo d in devices)
                Log.Write("  [" + d.TypeName + "] " + d.Name + "  hid=" + d.HardwareId);
        }
        // 虚拟设备检测查 Windows CoreAudio 端点（播放+录音），不查 Remote API 硬件名单
        private VirtualDevices.CheckResult CheckVirtualEndpoints()
        {
            var capture = new List<string>();
            var render = new List<string>();
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(CoreAudio.ECapture)) capture.Add(e.FriendlyName);
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(CoreAudio.ERender)) render.Add(e.FriendlyName);
            Log.Write("Windows 录音端点：" + string.Join(" | ", capture.ToArray()));
            Log.Write("Windows 播放端点：" + string.Join(" | ", render.ToArray()));
            return VirtualDevices.CheckEndpoints(capture, render);
        }
        private void RefreshAll()
        {
            string running = TranslatorProcess.FindRunningExeName();
            translatorLabel.Text = running != null
                ? "✔ SpeechTranslate 已找到（" + running + "），切换模式时自动静音/解除，不会叠音。"
                : "SpeechTranslate 未运行：请先打开它；没打开也不影响配置，打开后自动生效。";
            translatorLabel.ForeColor = running != null ? UiTheme.GreenText : UiTheme.WarnText;

            if (!vm.Available)
            {
                micCandidates = EndpointCandidates(CoreAudio.ECapture);
                speakerCandidates = EndpointCandidates(CoreAudio.ERender);
                micCombo.Items.Clear(); speakerCombo.Items.Clear();
                foreach (DeviceInfo d in micCandidates) micCombo.Items.Add(d.Name);
                foreach (DeviceInfo d in speakerCandidates) speakerCombo.Items.Add(d.Name);
                var pair0 = SelectCurrentPair();
                SelectCombo(micCombo, micCandidates, pair0.Mic);
                SelectCombo(speakerCombo, speakerCandidates, pair0.Speaker);
                var pre0 = BuildPreflightNow();
                detectLabel.Text = "✘ Voicemeeter 没连上：" + vm.LastError +
                    "\r\n点「一键配置」会自动从 VB-Audio 官方站下载安装缺失组件。";
                detectLabel.ForeColor = UiTheme.ErrorText;
                SetResult(string.Join("\r\n", pre0.Lines().ToArray()), false);
                return;
            }
            var inputs = vm.InputDevices();
            var outputs = vm.OutputDevices();
            LogDevices("枚举输入设备", inputs);
            LogDevices("枚举输出设备", outputs);
            var check = CheckVirtualEndpoints();
            // Banana 已连接时绝不提示重装；缺哪项具体写哪项，且不阻断一键配置
            if (check.AllOk)
            {
                detectLabel.Text = "✔ Voicemeeter Banana 已连接\r\n✔ Line 1 和虚拟设备齐全";
                detectLabel.ForeColor = UiTheme.GreenText;
            }
            else
            {
                detectLabel.Text = "✔ Voicemeeter Banana 已连接\r\n" +
                    "没检测到：" + string.Join("、", check.Missing.ToArray()) +
                    "。不影响一键配置；" +
                    (check.Line1 ? "如会议没声音再检查 Voicemeeter 设置。" : "Line 1 缺失时英语翻译路接不上，请装 VB-Cable 后重启电脑。");
                detectLabel.ForeColor = UiTheme.WarnText;
            }
            Log.Write("虚拟设备检测 Line1=" + check.Line1 + " Vin=" + check.Vin + " Aux=" + check.Aux + " B1=" + check.B1 + " B2=" + check.B2);

            micCandidates = DeviceMatcher.RealCandidates(inputs);
            speakerCandidates = DeviceMatcher.RealCandidates(outputs);
            micCombo.Items.Clear(); speakerCombo.Items.Clear();
            foreach (DeviceInfo d in micCandidates) micCombo.Items.Add(d.Name);
            foreach (DeviceInfo d in speakerCandidates) speakerCombo.Items.Add(d.Name);
            // 下拉默认同步为整套评分选择（已保存确认优先、耳麦成对），用户可直接改
            var pair = SelectCurrentPair();
            SelectCombo(micCombo, micCandidates, pair.Mic);
            SelectCombo(speakerCombo, speakerCandidates, pair.Speaker);
        }
        private static string DefaultName(int flow)
        {
            var ep = CoreAudio.DefaultEndpoint(flow);
            return ep != null ? ep.FriendlyName : "";
        }
        private void SelectCombo(ComboBox combo, List<DeviceInfo> candidates, DeviceInfo device)
        {
            if (candidates.Count == 0) { combo.SelectedIndex = -1; return; }
            int idx = device != null ? candidates.IndexOf(device) : 0;
            combo.SelectedIndex = idx >= 0 ? idx : 0;
        }

        private List<string> ActiveEndpointNames(int flow)
        {
            var names = new List<string>();
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(flow)) names.Add(e.FriendlyName);
            return names;
        }
        private DeviceMatcher.PairSelection SelectCurrentPair()
        {
            return DeviceMatcher.SelectPair(micCandidates, speakerCandidates,
                DefaultName(CoreAudio.ECapture), DefaultName(CoreAudio.ERender),
                cfg.MicName, cfg.MicHardwareId, cfg.SpeakerName, cfg.SpeakerHardwareId,
                ActiveEndpointNames(CoreAudio.ECapture), ActiveEndpointNames(CoreAudio.ERender),
                PcTypeDetector.Detect().Kind);
        }
        private void HighlightDeviceCombos(bool highlight)
        {
            Color bg = highlight ? Color.FromArgb(92, 64, 18) : UiTheme.Card;
            micCombo.BackColor = bg;
            speakerCombo.BackColor = bg;
            micCombo.ForeColor = Color.White;
            speakerCombo.ForeColor = Color.White;
        }

        // ---- v2.5 禁用不用声音设备：先备份原状态，绝不碰在用/虚拟线端点 ----
        private static string EndpointBackupPath
        { get { return Path.Combine(AppConfig.ConfigDir, "endpoint-backup.ini"); } }
        private List<string> DisableUnusedEndpoints(DeviceInfo mic, DeviceInfo speaker)
        {
            var lines = new List<string>();
            try
            {
                var protectedNames = new List<string>();
                if (mic != null) protectedNames.Add(mic.Name);
                if (speaker != null) protectedNames.Add(speaker.Name);
                if (!string.IsNullOrEmpty(cfg.MicName)) protectedNames.Add(cfg.MicName);
                if (!string.IsNullOrEmpty(cfg.SpeakerName)) protectedNames.Add(cfg.SpeakerName);
                var all = new List<CoreAudio.Endpoint>();
                all.AddRange(CoreAudio.ListEndpointsAll(CoreAudio.ERender));
                all.AddRange(CoreAudio.ListEndpointsAll(CoreAudio.ECapture));
                var candidates = EndpointCleanup.Pick(all, protectedNames);
                if (candidates.Count == 0)
                {
                    lines.Add("✔ 声音设备清理：没有明显不用的设备要禁用（不确定的真实设备不动）");
                    return lines;
                }
                // 先备份记录每个端点原状态（与已有备份合并），写成功才动手
                var backup = new List<EndpointCleanup.Candidate>();
                if (File.Exists(EndpointBackupPath))
                    backup = EndpointCleanup.ParseBackup(File.ReadAllText(EndpointBackupPath, Encoding.UTF8));
                foreach (var c in candidates)
                {
                    bool exists = false;
                    foreach (var b in backup) if (b.Id == c.Id) exists = true;
                    if (!exists) backup.Add(c);
                }
                Directory.CreateDirectory(AppConfig.ConfigDir);
                File.WriteAllText(EndpointBackupPath,
                    EndpointCleanup.SerializeBackup(backup), Encoding.UTF8);
                Log.Write("禁用不用设备前已备份 " + backup.Count + " 个端点原状态到 " + EndpointBackupPath);
                foreach (var c in candidates)
                {
                    string reason;
                    if (CoreAudio.SetEndpointVisibility(c.Id, false, out reason))
                        lines.Add("✔ 已禁用不用设备：" + c.Name + "（" + c.Reason +
                                  "；原状态已备份，点「恢复被禁用的声音设备」可还原）");
                    else
                        lines.Add("⚠ 没禁用 " + c.Name + "：" + reason + "，保持原样不动");
                }
            }
            catch (Exception ex)
            {
                Log.Write("禁用不用设备失败: " + ex);
                lines.Add("⚠ 声音设备清理没完成，保持原样不动：" + ex.Message);
            }
            return lines;
        }
        private void RestoreDisabledEndpoints()
        {
            try
            {
                if (!File.Exists(EndpointBackupPath))
                { SetResult("没有备份记录：本软件还没禁用过任何声音设备。", false); return; }
                var backup = EndpointCleanup.ParseBackup(
                    File.ReadAllText(EndpointBackupPath, Encoding.UTF8));
                if (backup.Count == 0)
                { SetResult("备份记录是空的，没有要恢复的设备。", false); return; }
                var lines = new List<string>();
                var remaining = new List<EndpointCleanup.Candidate>();
                foreach (var c in backup)
                {
                    string reason;
                    if (CoreAudio.SetEndpointVisibility(c.Id, true, out reason))
                        lines.Add("✔ 已恢复：" + c.Name);
                    else
                    {
                        lines.Add("⚠ 没恢复 " + c.Name + "：" + reason +
                                  "，可在 Windows 设置→系统→声音→更多声音设置里手动启用");
                        remaining.Add(c);
                    }
                }
                if (remaining.Count == 0) File.Delete(EndpointBackupPath);
                else File.WriteAllText(EndpointBackupPath,
                    EndpointCleanup.SerializeBackup(remaining), Encoding.UTF8);
                SetResult(string.Join("\r\n", lines.ToArray()), remaining.Count > 0);
                RefreshAll();
            }
            catch (Exception ex)
            {
                SetResult("⚠ 恢复没完成：" + ex.Message +
                          "，可在 Windows 更多声音设置里手动启用。", true);
            }
        }

        // ---- v2.5 一键自检诊断：逐段检测信号链，能自动修的直接修 ----
        private bool ParamIs(string name, float expected)
        {
            float v;
            return vm.GetFloat(name, out v) && Math.Abs(v - expected) < 0.01f;
        }
        private SignalChain.Report RunSelfCheck(bool sampleMic, float micPeak,
            bool autoFixTranslator, List<string> fixNotes)
        {
            // 自动修复 1：路由不对先整套重切当前模式
            if (vm.Available)
            {
                var expected = ModeLogic.BuildParameters(cfg.Mode, cfg.ToControls());
                bool routeBad = false;
                foreach (string k in new string[] { "Strip[0].Mute", "Strip[0].B1", "Strip[2].Mute",
                        "Strip[2].B1", "Strip[4].Mute", "Strip[4].A1", "Strip[4].B2", "Strip[4].B1" })
                    if (!ParamIs(k, expected[k])) routeBad = true;
                if (routeBad)
                {
                    ModeApplier.Apply(vm, cfg.Mode, cfg.ToControls());
                    fixNotes.Add("✔ 自检发现路由不对，已自动整套重切" + ModeLogic.ModeName(cfg.Mode));
                }
                // 自动修复 2：A1 失效自动改选
                string a1Cur; bool a1Read = vm.GetString("Bus[0].Device.name", out a1Cur);
                string a1Reason;
                A1State st = A1OutputRepairer.Evaluate(a1Read, a1Cur, vm.OutputDevices(),
                    ActiveEndpointNames(CoreAudio.ERender), out a1Reason);
                if (st != A1State.Healthy && st != A1State.Unknown)
                {
                    A1Result a1 = a1Repairer.Ensure(vm, vm.OutputDevices(),
                        ActiveEndpointNames(CoreAudio.ERender),
                        () => DefaultName(CoreAudio.ERender),
                        cfg.SpeakerName, cfg.SpeakerHardwareId, true, DateTime.UtcNow, 1500);
                    if (a1.Message.Length > 0) fixNotes.Add(a1.Message);
                    if ((a1.Action == A1Action.Repaired || a1.Action == A1Action.SwitchedBack) && a1.Candidate != null)
                    { cfg.SpeakerName = a1.Candidate.Name; cfg.SpeakerHardwareId = a1.Candidate.HardwareId; cfg.Save(); }
                }
            }
            // 自动修复 3：应用指派（没打开/没会话不算失败，打开后自动配）
            var routing = AppAudioRouting.ApplyForMode(cfg.Mode);
            var snap = new SignalChain.Snapshot();
            snap.VmConnected = vm.Available;
            snap.VmError = vm.LastError;
            snap.MicName = cfg.MicName;
            snap.MicSignalSampled = sampleMic;
            snap.MicPeak = micPeak;
            snap.CableRenderName = cfg.CableRenderName;
            snap.CableCaptureName = cfg.CableCaptureName;
            string strip2; snap.Strip2Name = vm.Available && vm.GetString("Strip[2].Device.name", out strip2) ? strip2 : "";
            var exp = ModeLogic.BuildParameters(cfg.Mode, cfg.ToControls());
            snap.EnglishRouteOk = vm.Available && ParamIs("Strip[2].Mute", exp["Strip[2].Mute"]) &&
                                  ParamIs("Strip[2].B1", exp["Strip[2].B1"]);
            snap.EnglishDetail = cfg.Mode == VoiceMode.Translate
                ? (snap.EnglishRouteOk ? "合成英语进 B1，对方能听到英文"
                                       : "合成英语没进 B1（英语路静音或 B1 没点亮），对方听不到英文")
                : (snap.EnglishRouteOk ? "当前" + ModeLogic.ModeName(cfg.Mode) + "，英语路已静音，原声进 B1"
                                       : "英语路状态和当前模式对不上");
            snap.OtherRouteOk = vm.Available && ParamIs("Strip[4].A1", exp["Strip[4].A1"]) &&
                                ParamIs("Strip[4].B2", exp["Strip[4].B2"]) &&
                                ParamIs("Strip[4].B1", 0f);
            snap.OtherDetail = cfg.Mode == VoiceMode.Translate
                ? (snap.OtherRouteOk ? "对方声音进 B2 翻译，不回送 B1，无回声"
                                     : "对方声音没正确进 B2，翻译软件收不到对方英文")
                : (snap.OtherRouteOk ? "对方声音进耳机，不进 B2，不会叠音"
                                     : "对方声音路由和当前模式对不上");
            string a1Now = ""; bool a1OkRead = vm.Available && vm.GetString("Bus[0].Device.name", out a1Now);
            string a1Why = "";
            A1State a1State = vm.Available
                ? A1OutputRepairer.Evaluate(a1OkRead, a1Now, vm.OutputDevices(),
                      ActiveEndpointNames(CoreAudio.ERender), out a1Why)
                : A1State.Unknown;
            snap.A1Ok = a1State == A1State.Healthy;
            snap.A1Name = a1OkRead ? a1Now : "";
            snap.A1Detail = a1Why;
            foreach (string line in routing.Lines)
            {
                var app = new SignalChain.AppItem();
                foreach (AppAudioRouting.AppGroup g in AppAudioRouting.AllGroups)
                    if (line.Contains(AppAudioRouting.GroupLabel(g))) app.Label = AppAudioRouting.GroupLabel(g);
                if (app.Label.Length == 0) continue;
                app.Detail = line.TrimStart('✔', '⚠', '✘', ' ');
                int sp = app.Detail.IndexOf(' ');
                if (sp > 0) app.Detail = app.Detail.Substring(sp + 1);
                app.Status = line.StartsWith("✔") ? SignalChain.ItemStatus.Pass
                           : line.Contains("没打开") ? SignalChain.ItemStatus.Pending
                           : SignalChain.ItemStatus.Warn;
                snap.Apps.Add(app);
            }
            // SpeechTranslate 四项 + 识别/翻译/TTS 只读核对；手动自检时能自动改的直接改
            var desired = new SpeechTranslateConfig.DesiredSettings
            {
                MicName = SpeechTranslateConfig.WindowsDisplayNameForMic(cfg.MicName),
                SpeakerName = SpeechTranslateConfig.WindowsDisplayNameForSpeaker(cfg.SpeakerName),
                Line1Name = cfg.CableRenderName != "" ? cfg.CableRenderName
                            : SpeechTranslateConfig.Line1DisplayName(),
                OutB2Name = SpeechTranslateConfig.OutB2DisplayName()
            };
            snap.TranslatorLines = SpeechTranslateConfig.VerifyCurrent(desired, cfg.TranslatorConfigPath);
            bool translatorBad = false;
            foreach (string l in snap.TranslatorLines) if (!l.StartsWith("✔")) translatorBad = true;
            if (translatorBad && autoFixTranslator)
            {
                DeviceInfo mic = null, speaker = null;
                foreach (DeviceInfo d in micCandidates) if (d.Name == cfg.MicName) mic = d;
                foreach (DeviceInfo d in speakerCandidates) if (d.Name == cfg.SpeakerName) speaker = d;
                bool ok;
                fixNotes.Add(ConfigureTranslatorStep(mic, speaker, out ok));
                snap.TranslatorLines = SpeechTranslateConfig.VerifyCurrent(desired, cfg.TranslatorConfigPath);
            }
            snap.TranslatorRunning = TranslatorProcess.FindRunningExeName() != null;
            try
            {
                var protectedNames = new List<string> { cfg.MicName, cfg.SpeakerName };
                var allEp = new List<CoreAudio.Endpoint>();
                allEp.AddRange(CoreAudio.ListEndpointsAll(CoreAudio.ERender));
                allEp.AddRange(CoreAudio.ListEndpointsAll(CoreAudio.ECapture));
                var left = EndpointCleanup.Pick(allEp, protectedNames);
                if (left.Count == 0)
                    snap.CleanupLines.Add("✔ 没有明显不用的设备干扰（Voicemod/显示器音箱/16ch 口已清理或不存在）");
                else
                {
                    var names = new List<string>();
                    foreach (var c in left) names.Add(c.Name);
                    snap.CleanupLines.Add("✔ 声音设备保持原样（不自动禁用）：" +
                        string.Join("、", names.ToArray()) + " 开着不影响使用");
                }
            }
            catch (Exception ex) { Log.Write("自检设备清理状态失败: " + ex.Message); }
            var report = SignalChain.Evaluate(snap);
            Log.Write("信号链自检 fail=" + report.HasFail + " warn=" + report.HasWarn +
                      " pending=" + report.HasPending);
            foreach (string l in report.Lines()) Log.Write("  自检 " + l);
            return report;
        }
        private void SelfCheckDiagnostic()
        {
            if (micCandidates.Count == 0) RefreshAll();
            MessageBox.Show(this,
                "点「确定」后，请对着麦克风大声说一句话（比如数 1、2、3），说 3 秒。\r\n" +
                "软件会逐段检测整条信号链，能自动修的直接修。",
                "一键自检诊断", MessageBoxButtons.OK, MessageBoxIcon.Information);
            float peak = -1;
            string micWinName = SpeechTranslateConfig.WindowsDisplayNameForMic(cfg.MicName);
            DateTime until = DateTime.Now.AddSeconds(3);
            while (DateTime.Now < until)
            {
                float p = CoreAudio.MicPeak(micWinName);
                if (p > peak) peak = p;
                Application.DoEvents();
                Thread.Sleep(80);
            }
            var fixNotes = new List<string>();
            var report = RunSelfCheck(true, peak, true, fixNotes);
            var lines = new List<string>();
            lines.AddRange(fixNotes);
            lines.Add("—— 信号链自检 ——");
            lines.AddRange(report.Lines());
            lines.Add(report.Summary());
            if (report.HasFail)
                lines.Add("还修不好点「一键导出诊断包」，把 zip 发给我们排查，不用远程连接。");
            SetResult(string.Join("\r\n", lines.ToArray()), report.HasFail);
            RefreshAll();
        }

        // 一键配置：检测评分选设备（拿不准先确认） -> 基础设置 -> 系统默认 -> 绑定 SpeechTranslate -> 切翻译模式
        private void RememberWizardBounds() { RememberWizardBounds(true); }
        private void RememberWizardBounds(bool save)
        {
            if (WindowState != FormWindowState.Normal) return;
            cfg.WizardWinX = Location.X; cfg.WizardWinY = Location.Y;
            cfg.WizardWinW = ClientSize.Width; cfg.WizardWinH = ClientSize.Height;
            if (save) cfg.Save();
        }
        private void OneClickConfigure()
        {
            var lines = new List<string>();
            bool allOk = true;
            // 预检先行：缺什么列清，缺 Banana/Line 1 一键官方安装+重启续跑
            micCandidates = EndpointCandidates(CoreAudio.ECapture);
            speakerCandidates = EndpointCandidates(CoreAudio.ERender);
            var preflight = BuildPreflightNow();
            lines.AddRange(preflight.Lines());
            if (preflight.MissingInstallable)
            {
                bool proceed = InstallMissingComponents(preflight, lines);
                SetResult(string.Join("\r\n", lines.ToArray()), !proceed);
                RefreshAll();
                return;
            }
            if (!vm.Available)
            {
                // 组件在但没连上：自动重试连接/拉起一次（自检失败自动修复）
                Log.Write("一键配置时 Voicemeeter 未连接，自动重试连接");
                vm.Connect();
            }
            if (!vm.Available)
            {
                lines.Add("✘ Voicemeeter 组件在但没连上：" + vm.LastError +
                          "。请重启电脑后再点一键配置；还不行点「一键导出诊断包」发给我们。");
                SetResult(string.Join("\r\n", lines.ToArray()), true);
                return;
            }
            string confirmedMicText = pendingDeviceConfirmation ? micCombo.Text : "";
            string confirmedSpeakerText = pendingDeviceConfirmation ? speakerCombo.Text : "";
            var inputs = vm.InputDevices();
            var outputs = vm.OutputDevices();
            LogDevices("一键配置枚举输入设备", inputs);
            LogDevices("一键配置枚举输出设备", outputs);
            micCandidates = DeviceMatcher.RealCandidates(inputs);
            speakerCandidates = DeviceMatcher.RealCandidates(outputs);
            // 完整检测：软件是否存在、设备分类计数（每台电脑设备不同，先检测判断再设置）
            var vcheck = CheckVirtualEndpoints();
            int virtualCount = 0, displayCount = 0;
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(CoreAudio.ECapture))
                if (DeviceMatcher.IsVirtual(e.FriendlyName)) virtualCount++;
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(CoreAudio.ERender))
                if (DeviceMatcher.IsVirtual(e.FriendlyName)) virtualCount++;
            foreach (DeviceInfo d in outputs)
                if (!DeviceMatcher.IsVirtual(d.Name) && DeviceMatcher.IsDisplaySpeaker(d.Name)) displayCount++;
            bool whatsappRunning = false, browserRunning = false, teamsRunning = false;
            try
            {
                foreach (Process proc in Process.GetProcesses())
                {
                    try
                    {
                        var kind = AppAudioRouting.ClassifyProcess(proc.ProcessName);
                        if (kind == AppAudioRouting.AppKind.WhatsAppDesktop) whatsappRunning = true;
                        else if (kind == AppAudioRouting.AppKind.Browser) browserRunning = true;
                        else if (kind == AppAudioRouting.AppKind.Teams) teamsRunning = true;
                    }
                    catch { }
                    finally { proc.Dispose(); }
                }
            }
            catch { }
            lines.Add("运行状态：SpeechTranslate " + (TranslatorProcess.FindRunningExeName() != null ? "✔运行中" : "未运行（打开后自动生效）") +
                      "；桌面 WhatsApp " + (whatsappRunning ? "✔运行中" : "未运行") +
                      "；Chrome/Edge " + (browserRunning ? "✔运行中" : "未运行") +
                      "；Teams " + (teamsRunning ? "✔运行中" : "未运行"));
            lines.Add("检测到麦克风 " + micCandidates.Count + " 台、耳机/音箱 " + speakerCandidates.Count + " 台");
            var pcType = PcTypeDetector.Detect();
            lines.Add("电脑类型：" + pcType.Label + "（" + pcType.Reason + "）" +
                      (pcType.Kind == PcKind.Laptop ? "，麦克风优先自带麦克风阵列，有 USB 耳麦结合评分与实测"
                       : pcType.Kind == PcKind.Desktop ? "，麦克风优先外接/USB 耳麦"
                       : "，麦克风按通用评分选"));
            // A1 失效预检：为空/断开/打不开（含蓝牙耳机采样率/独占）先明说，一键配置自动改选修复
            string a1Current; bool a1ReadOk = vm.GetString("Bus[0].Device.name", out a1Current);
            string a1Reason;
            A1State a1State = A1OutputRepairer.Evaluate(a1ReadOk, a1Current, outputs,
                ActiveEndpointNames(CoreAudio.ERender), out a1Reason);
            bool a1WasBroken = a1State != A1State.Healthy && a1State != A1State.Unknown;
            if (a1WasBroken)
                lines.Add("⚠ 检测到耳机输出失效（" + a1Reason + "），一键配置会自动改选已连接的耳机/音箱、" +
                          "重启音频引擎并读回验证，不用去 Voicemeeter 里选 A1。");
            if (!vcheck.Line1) allOk = false;
            var pair = SelectCurrentPair();
            DeviceInfo mic = pair.Mic;
            DeviceInfo speaker = pair.Speaker;
            bool confirmedByUser = false;
            // 第二次点一键配置 = 确认下拉框里选的设备（拿不准时停在这里等确认）
            if (pendingDeviceConfirmation && confirmedMicText.Length > 0 && confirmedSpeakerText.Length > 0)
            {
                DeviceInfo confirmedMic = null, confirmedSpeaker = null;
                foreach (DeviceInfo d in micCandidates) if (d.Name == confirmedMicText) confirmedMic = d;
                foreach (DeviceInfo d in speakerCandidates) if (d.Name == confirmedSpeakerText) confirmedSpeaker = d;
                if (confirmedMic != null && confirmedSpeaker != null)
                {
                mic = confirmedMic;
                speaker = confirmedSpeaker;
                confirmedByUser = true;
                pendingDeviceConfirmation = false;
                HighlightDeviceCombos(false);
                lines.Add("✔ 已按你确认的设备继续配置，确认结果会保存，以后自动用这两台");
                }
            }
            if (mic == null) { lines.Add("✘ 麦克风：没找到真实麦克风，请连接麦克风后重新一键配置"); allOk = false; }
            else lines.Add("✔ 麦克风：" + mic.Name);
            if (speaker == null) { lines.Add("✘ 耳机未连接：没找到耳机/音箱，请先连上耳机再点一键配置"); allOk = false; }
            else if (DeviceMatcher.IsDisplaySpeaker(speaker.Name))
            {
                lines.Add("⚠ 耳机未连接：只检测到显示器音箱 " + speaker.Name + "，请先连上耳机再点一键配置（外放会回环，翻译软件扬声器也不会硬设到显示器音箱）");
                allOk = false;
            }
            else if (!DeviceMatcher.IsHeadphone(speaker.Name))
                lines.Add("✔ 耳机/音箱：" + speaker.Name + "（提醒：用音箱外放会回环，最好戴耳机）");
            else lines.Add("✔ 耳机：" + speaker.Name);
            // 评分透明：为什么选这台、多台候选各多少分都写清
            lines.Add(DeviceMatcher.DescribeCandidates("麦克风", pair.MicCandidates, mic));
            lines.Add(DeviceMatcher.DescribeCandidates("耳机/音箱", pair.SpeakerCandidates, speaker));
            if (pair.PairBonus > 0)
                lines.Add("✔ " + pair.PairReason + "（成对加分 " + pair.PairBonus + "）");
            Log.Write("设备选择 mic=" + (mic != null ? mic.Name : "(无)") +
                      " speaker=" + (speaker != null ? speaker.Name : "(无)") +
                      " margin=" + pair.Margin + " needsConfirm=" + pair.NeedsConfirmation +
                      " pairBonus=" + pair.PairBonus + " confirmedByUser=" + confirmedByUser);
            if (mic == null || speaker == null)
            {
                SetResult(string.Join("\r\n", lines.ToArray()), true);
                return;
            }
            // 下拉框同步显示选中的设备
            micCombo.Items.Clear(); speakerCombo.Items.Clear();
            foreach (DeviceInfo d in micCandidates) micCombo.Items.Add(d.Name);
            foreach (DeviceInfo d in speakerCandidates) speakerCombo.Items.Add(d.Name);
            SelectCombo(micCombo, micCandidates, mic);
            SelectCombo(speakerCombo, speakerCandidates, speaker);
            // 拿不准不硬选：停在确认步，高亮下拉框，用户确认一次后保存 HardwareId 以后自动用
            if (pair.NeedsConfirmation && !confirmedByUser)
            {
                pendingDeviceConfirmation = true;
                pendingMicName = mic.Name;
                pendingSpeakerName = speaker.Name;
                HighlightDeviceCombos(true);
                lines.Add("⚠ " + pair.ConfirmationReason + "，先不硬选。请看上面两个高亮的下拉框，" +
                          "确认麦克风和耳机选对了（不对就改下拉框），再点一次「一键配置」继续；" +
                          "确认后会保存，以后这台电脑自动用这两台，不用再确认。");
                SetResult(string.Join("\r\n", lines.ToArray()), false);
                Log.Write("设备选择拿不准，等待用户确认 mic=" + pendingMicName + " speaker=" + pendingSpeakerName);
                return;
            }
            HighlightDeviceCombos(false);

            string baseMsg;
            bool baseOk = ApplyBaseDevices(mic, speaker, out baseMsg);
            if (!baseOk)
            {
                // 自检失败自动修复：重启音频引擎后自动重试一次，不用人操作
                lines.Add("⚠ 基础设置第一次没完全成功，正在自动重启音频引擎重试…");
                vm.RestartEngine();
                Thread.Sleep(2200);
                baseOk = ApplyBaseDevices(mic, speaker, out baseMsg);
                if (baseOk) baseMsg += "（自动重试后成功）";
            }
            lines.Add((baseOk ? "✔ " : "✘ ") + baseMsg);
            if (!baseOk) allOk = false;

            // A1 复检：基础设置后仍失效（选的耳机已断开/蓝牙打不开等）立刻自动修复改选
            {
                string nowCurrent; bool nowReadOk = vm.GetString("Bus[0].Device.name", out nowCurrent);
                string nowReason;
                A1State nowState = A1OutputRepairer.Evaluate(nowReadOk, nowCurrent, vm.OutputDevices(),
                    ActiveEndpointNames(CoreAudio.ERender), out nowReason);
                if (nowState != A1State.Healthy && nowState != A1State.Unknown)
                {
                    A1Result a1 = a1Repairer.Ensure(vm, vm.OutputDevices(),
                        ActiveEndpointNames(CoreAudio.ERender),
                        () => DefaultName(CoreAudio.ERender),
                        speaker.Name, speaker.HardwareId, true, DateTime.UtcNow, 1500);
                    if (a1.Message.Length > 0) lines.Add(a1.Message);
                    if ((a1.Action == A1Action.Repaired || a1.Action == A1Action.SwitchedBack) && a1.Candidate != null)
                    {
                        speaker = a1.Candidate;
                        cfg.SpeakerName = speaker.Name; cfg.SpeakerHardwareId = speaker.HardwareId; cfg.Save();
                        SelectCombo(speakerCombo, speakerCandidates, speaker);
                    }
                    else allOk = false;
                }
                else if (a1WasBroken)
                    lines.Add("✔ 耳机输出已修复并读回确认：" + nowCurrent);
            }

            string defaultsMsg;
            bool defaultsOk = SetWindowsDefaultsInternal(out defaultsMsg);
            lines.Add((defaultsOk ? "✔ " : "✘ ") + defaultsMsg);
            if (!defaultsOk) allOk = false;

            // v2.7 回退修复：禁用不用设备默认关闭（v2.5 引入，曾误伤真机），
            // 不再在一键配置里自动禁用任何设备；已禁用的点「恢复被禁用的声音设备」还原。
            lines.Add("✔ 声音设备保持原样（不自动禁用任何设备）");
            bool translatorOk;
            lines.Add(ConfigureTranslatorStep(mic, speaker, out translatorOk));
            if (!translatorOk) allOk = false;

            // 按应用指派：桌面 WhatsApp/Teams 输出恒 AUX；Chrome/Edge 翻译模式 AUX（网页版 WhatsApp）
            var routing = AppAudioRouting.ApplyForMode(VoiceMode.Translate);
            lines.AddRange(routing.Lines);
            if (routing.AnyFailure) allOk = false;
            string running = TranslatorProcess.FindRunningExeName();
            cfg.TranslatorExe = running ?? TranslatorProcess.DefaultExe;

            cfg.Mode = VoiceMode.Translate;
            var failed = ModeApplier.Apply(vm, cfg.Mode, cfg.ToControls());
            if (failed.Count == 0) lines.Add("✔ 已切到翻译模式，对方只听合成英语");
            else { lines.Add("✘ 切翻译模式有 " + failed.Count + " 项没生效，点主界面「声音异常？点此重置」后重试"); allOk = false; }
            if (running != null) CoreAudio.SetProcessMute(cfg.TranslatorExe, false);

            // 配置后自动跑信号链自检，全部通过才报配置完成，有问题明确列出
            var fixNotes = new List<string>();
            var selfReport = RunSelfCheck(false, -1, false, fixNotes);
            lines.AddRange(fixNotes);
            lines.Add("—— 信号链自检 ——");
            lines.AddRange(selfReport.Lines());
            lines.Add(selfReport.Summary());
            if (selfReport.HasFail) allOk = false;
            cfg.WizardDone = baseOk && !selfReport.HasFail;
            cfg.Save();
            if (baseOk && !selfReport.HasFail) ComponentSetup.InstallState.Clear();
            lines.Add("没打开的应用打开后会自动配置，不用手动改。");
            lines.Add("下一步：戴上耳机，点主界面「翻译模式」，打开 WhatsApp 或 Teams 打电话就能用；" +
                      "不确定麦克风/耳机对不对，点上面「测试麦克风」说一句话、「播放耳机测试音」听一下。");
            SetResult(string.Join("\r\n", lines.ToArray()), !allOk);
            Log.Write("一键配置完成 mic=" + mic.Name + " speaker=" + speaker.Name + " baseOk=" + baseOk + " defaultsOk=" + defaultsOk + " translator=" + cfg.TranslatorExe);
            RefreshAll();
        }

        // 自动设置 SpeechTranslate 一步：运行时先请用户关闭（防退出覆盖配置），写完提示重新打开。
        private string ConfigureTranslatorStep(DeviceInfo mic, DeviceInfo speaker, out bool ok)
        {
            ok = false;
            // 期望值全部来自本机检测：麦克风/耳机用检测到的真实设备 Windows 显示名
            bool earphoneConnected = speaker != null && !DeviceMatcher.IsDisplaySpeaker(speaker.Name);
            var desired = new SpeechTranslateConfig.DesiredSettings
            {
                MicName = SpeechTranslateConfig.WindowsDisplayNameForMic(mic != null ? mic.Name : cfg.MicName),
                SpeakerName = earphoneConnected
                    ? SpeechTranslateConfig.WindowsDisplayNameForSpeaker(speaker.Name) : "",
                Line1Name = (cfg.CableRenderName != "" && VirtualDevices.PairConsistent(cfg.CableRenderName, cfg.CableCaptureName))
                    ? cfg.CableRenderName : SpeechTranslateConfig.Line1DisplayName(),
                OutB2Name = SpeechTranslateConfig.OutB2DisplayName()
            };
            bool wasRunning = SpeechTranslateConfig.IsRunning();
            while (SpeechTranslateConfig.IsRunning())
            {
                DialogResult r = MessageBox.Show(this,
                    "自动设置 SpeechTranslate 需要先关闭它，不然它退出时可能把改好的配置覆盖回去。\r\n\r\n" +
                    "请关闭 SpeechTranslate 后点「确定」；点「取消」跳过这步，之后按主界面「使用清单」手动设四项。",
                    "请先关闭 SpeechTranslate", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
                if (r != DialogResult.OK)
                {
                    Log.Write("自动设置 SpeechTranslate：用户取消，跳过");
                    return "⚠ 自动设置翻译软件已跳过，请按使用清单手动设四项";
                }
                Thread.Sleep(500);
            }
            var res = SpeechTranslateConfig.Configure(desired, cfg.TranslatorConfigPath);
            if (res.StrongEvidence && !string.IsNullOrEmpty(res.ConfigFile))
            { cfg.TranslatorConfigPath = res.ConfigFile; cfg.Save(); }
            string tail = wasRunning ? "，请重新打开 SpeechTranslate"
                        : (res.Status == SpeechTranslateConfig.Status.Success ? "，打开 SpeechTranslate 后生效" : "");
            string head;
            switch (res.Status)
            {
                case SpeechTranslateConfig.Status.Success:
                    ok = earphoneConnected;
                    head = "✔ " + res.Message + tail;
                    break;
                case SpeechTranslateConfig.Status.AlreadyCorrect:
                    ok = earphoneConnected;
                    head = "✔ " + res.Message + tail;
                    break;
                case SpeechTranslateConfig.Status.Error:
                    head = "⚠ " + res.Message + tail;
                    break;
                default:
                    head = "⚠ " + res.Message + tail;
                    break;
            }
            if (!earphoneConnected)
                head += "\r\n   ⚠ 扬声器：耳机未连接，请先连上耳机再点一键配置";
            // 逐项读回验证结果（配置整体没认出时不逐项重复报，上面一句已说明）
            if (res.Status != SpeechTranslateConfig.Status.NoDeviceNames &&
                res.Status != SpeechTranslateConfig.Status.NotFound)
                foreach (string item in res.ItemLines)
                    head += "\r\n   " + item;
            return head;
        }
        private void AutoConfigureTranslatorStandalone()
        {
            DeviceInfo speaker = null, mic = null;
            if (speakerCombo.SelectedIndex >= 0 && speakerCombo.SelectedIndex < speakerCandidates.Count)
                speaker = speakerCandidates[speakerCombo.SelectedIndex];
            if (micCombo.SelectedIndex >= 0 && micCombo.SelectedIndex < micCandidates.Count)
                mic = micCandidates[micCombo.SelectedIndex];
            bool ok;
            string line = ConfigureTranslatorStep(mic, speaker, out ok);
            RefreshAll();
            SetResult(line, !ok);
        }

        private void ApplyManual()
        {
            if (!vm.Available) { SetResult("Voicemeeter 没连上，先装好 Banana。", true); return; }
            if (micCombo.SelectedIndex < 0 || speakerCombo.SelectedIndex < 0)
            { SetResult("请先选麦克风和耳机。", true); return; }
            DeviceInfo mic = micCandidates[micCombo.SelectedIndex];
            DeviceInfo speaker = speakerCandidates[speakerCombo.SelectedIndex];
            pendingDeviceConfirmation = false;
            HighlightDeviceCombos(false);
            string msg;
            bool ok = ApplyBaseDevices(mic, speaker, out msg);
            cfg.WizardDone = ok;
            cfg.Save();
            string warn = DeviceMatcher.IsDisplaySpeaker(speaker.Name)
                ? "\r\n⚠ 你选的是显示器音箱，外放会回环，翻译时会自己翻译自己，最好换耳机。" : "";
            SetResult((ok ? "✔ " : "✘ ") + msg + warn, !ok);
        }

        private bool ApplyBaseDevices(DeviceInfo mic, DeviceInfo speaker, out string message)
        {
            if (DeviceMatcher.IsVirtual(speaker.Name))
            { message = "耳机不能选虚拟设备，请选真实耳机或音箱。"; return false; }
            var inputs = vm.InputDevices();
            var renderNames = new List<string>();
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(CoreAudio.ERender)) renderNames.Add(e.FriendlyName);
            var cablePair = VirtualDevices.ChoosePair(inputs, renderNames);
            DeviceInfo line1 = cablePair.Capture;
            if (line1 == null)
            { message = "基础设置：没找到虚拟线（VB-CABLE / Line 1），英语翻译路接不上，请安装 VB-Cable 后重启电脑再来。"; return false; }
            cfg.CableRenderName = cablePair.RenderName; cfg.CableCaptureName = line1.Name;
            cfg.MicName = mic.Name; cfg.MicHardwareId = mic.HardwareId;
            cfg.SpeakerName = speaker.Name; cfg.SpeakerHardwareId = speaker.HardwareId;
            if (string.IsNullOrEmpty(cfg.TranslatorExe)) cfg.TranslatorExe = TranslatorProcess.DefaultExe;
            var fails = new List<string>();
            if (!vm.SetString("Strip[0].Device.wdm", mic.Name)) fails.Add("麦克风设备");
            if (!vm.SetString("Strip[2].Device.wdm", line1.Name)) fails.Add("虚拟线设备");
            if (!vm.SetString("Bus[0].Device.wdm", speaker.Name)) fails.Add("耳机设备");
            string[] labels = { "中文麦克风", "变声麦", "英语翻译", "网页声音", "对方声音" };
            for (int i = 0; i < 5; i++)
                if (!vm.SetString("Strip[" + i + "].Label", labels[i])) fails.Add(labels[i] + "改名");
            Thread.Sleep(150);
            // 读回验证：三路设备与五路中文名逐项核对
            var verify = new List<string>();
            Action<string, string, string> checkString = (param, expected, label) =>
            {
                string actual;
                if (!vm.GetString(param, out actual) || string.IsNullOrEmpty(actual))
                    verify.Add(label + "读回为空");
                else if (!string.Equals(actual.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase) &&
                         !DeviceMatcher.CoreName(actual).Contains(DeviceMatcher.CoreName(expected)) &&
                         !DeviceMatcher.CoreName(expected).Contains(DeviceMatcher.CoreName(actual)))
                    verify.Add(label + "读回是「" + actual + "」");
            };
            // Device.wdm/ks/mme/asio 是只写参数，读回必须用只读的 Device.name（官方参数表）
            checkString("Strip[0].Device.name", mic.Name, "麦克风设备");
            checkString("Strip[2].Device.name", line1.Name, "虚拟线设备");
            // 读回校验两头配对一致：Strip2 实际设备与 Messenger输入 必须是同一套虚拟线
            string strip2Actual;
            if (vm.GetString("Strip[2].Device.name", out strip2Actual) && !string.IsNullOrEmpty(strip2Actual) &&
                cablePair.RenderName != "" && !VirtualDevices.PairConsistent(cablePair.RenderName, strip2Actual))
                verify.Add("虚拟线两头不一致（" + cablePair.RenderName + " ↔ " + strip2Actual + "）");
            if (!cablePair.Complete)
                verify.Add("虚拟线缺一头（" + cablePair.Describe() + "），请装 VB-Cable 后重启再一键配置");
            checkString("Bus[0].Device.name", speaker.Name, "耳机设备");
            for (int i = 0; i < 5; i++) checkString("Strip[" + i + "].Label", labels[i], labels[i] + "改名");
            foreach (string v in verify) if (!fails.Contains(v)) fails.Add(v);
            Log.Write("应用基础设置 mic=" + mic.Name + " speaker=" + speaker.Name + " cable=" + cablePair.Describe() + " fails=" + fails.Count);
            if (fails.Count == 0) { message = "基础设置完成（麦克风、虚拟线英语路 " + cablePair.Describe() + "、耳机、五路中文名）"; return true; }
            message = "基础设置有几项没设上：" + string.Join("、", fails.ToArray()) + "。请确认设备没被其他软件独占，点「声音异常？点此重置」后重试。";
            return false;
        }

        private bool SetWindowsDefaultsInternal(out string message)
        {
            var render = CoreAudio.FindVoicemeeterEndpoint(CoreAudio.ERender, false);
            var capture = CoreAudio.FindVoicemeeterEndpoint(CoreAudio.ECapture, false);
            if (render == null || capture == null)
            {
                message = "系统默认设备：没找到 Voicemeeter 虚拟设备，请手动打开 Windows 设置→系统→声音，输出选 Voicemeeter Input，输入选 Voicemeeter Out B1。";
                return false;
            }
            if (!cfg.DefaultsSaved)
            {
                var prevR = CoreAudio.DefaultEndpoint(CoreAudio.ERender);
                var prevC = CoreAudio.DefaultEndpoint(CoreAudio.ECapture);
                cfg.PrevDefaultRenderId = prevR != null ? prevR.Id : "";
                cfg.PrevDefaultCaptureId = prevC != null ? prevC.Id : "";
                cfg.DefaultsSaved = true;
                cfg.Save();
            }
            bool okR = CoreAudio.SetDefaultEndpoint(render.Id);
            bool okC = CoreAudio.SetDefaultEndpoint(capture.Id);
            Log.Write("设置系统默认设备 render=" + render.FriendlyName + " ok=" + okR + " capture=" + capture.FriendlyName + " ok=" + okC);
            if (okR && okC) { message = "系统默认输出已设为 Voicemeeter Input，默认输入已设为 Voicemeeter Out B1"; return true; }
            message = "系统默认设备自动设置没完全成功，请手动打开 Windows 设置→系统→声音，输出选 Voicemeeter Input，输入选 Voicemeeter Out B1。";
            return false;
        }
        private void RestoreWindowsDefaults()
        {
            if (!cfg.DefaultsSaved || (cfg.PrevDefaultRenderId == "" && cfg.PrevDefaultCaptureId == ""))
            {
                SetResult("没有保存过原来的默认设备，无法恢复。请在 Windows 声音设置里手动选回你的耳机和麦克风。", true);
                return;
            }
            bool ok = true;
            if (cfg.PrevDefaultRenderId != "") ok = CoreAudio.SetDefaultEndpoint(cfg.PrevDefaultRenderId) && ok;
            if (cfg.PrevDefaultCaptureId != "") ok = CoreAudio.SetDefaultEndpoint(cfg.PrevDefaultCaptureId) && ok;
            SetResult(ok ? "✔ 已恢复原来的系统默认设备。" : "恢复没完全成功，请在 Windows 声音设置里手动选回。", !ok);
        }
    }



    // ---- v2.5 电脑类型识别：笔记本/台式机，麦克风选择按类型优先 ----
    public enum PcKind { Unknown = 0, Laptop = 1, Desktop = 2 }
    public static class PcTypeDetector
    {
        public class Result
        {
            public PcKind Kind = PcKind.Unknown;
            public string Reason = "";
            public string Label
            {
                get { return Kind == PcKind.Laptop ? "笔记本" : Kind == PcKind.Desktop ? "台式机" : "类型未确定"; }
            }
        }
        // 纯逻辑：机箱类型（SMBIOS ChassisTypes）+ 有无电池判定，可自测
        public static Result Classify(List<int> chassisTypes, bool? hasBattery)
        {
            var laptopChassis = new HashSet<int> { 8, 9, 10, 11, 14, 30, 31, 32 };
            var desktopChassis = new HashSet<int> { 3, 4, 5, 6, 7, 15, 16, 35, 36 };
            bool chassisLaptop = false, chassisDesktop = false;
            foreach (int t in chassisTypes ?? new List<int>())
            {
                if (laptopChassis.Contains(t)) chassisLaptop = true;
                if (desktopChassis.Contains(t)) chassisDesktop = true;
            }
            if (chassisLaptop)
                return new Result { Kind = PcKind.Laptop, Reason = "机箱类型是笔记本" };
            if (chassisDesktop && hasBattery != true)
                return new Result { Kind = PcKind.Desktop, Reason = "机箱类型是台式机" };
            if (hasBattery == true)
                return new Result { Kind = PcKind.Laptop, Reason = "检测到电池" };
            if (hasBattery == false && chassisDesktop)
                return new Result { Kind = PcKind.Desktop, Reason = "台式机箱且无电池" };
            if (hasBattery == false)
                return new Result { Kind = PcKind.Desktop, Reason = "无电池" };
            return new Result { Kind = PcKind.Unknown, Reason = "机箱/电池信号不足，按通用评分选" };
        }
        private static Result cached;
        public static Result Detect()
        {
            if (cached != null) return cached;
            var chassis = new List<int>();
            bool? battery = null;
            try
            {
                using (var searcher = new System.Management.ManagementObjectSearcher(
                    "SELECT ChassisTypes FROM Win32_SystemEnclosure"))
                    foreach (System.Management.ManagementObject obj in searcher.Get())
                    {
                        var types = obj["ChassisTypes"] as ushort[];
                        if (types != null) foreach (ushort t in types) chassis.Add(t);
                    }
            }
            catch (Exception ex) { Log.Write("检测机箱类型失败: " + ex.Message); }
            try
            {
                using (var searcher = new System.Management.ManagementObjectSearcher(
                    "SELECT BatteryStatus FROM Win32_Battery"))
                {
                    int count = 0;
                    foreach (System.Management.ManagementObject obj in searcher.Get()) count++;
                    battery = count > 0;
                }
            }
            catch (Exception ex) { Log.Write("检测电池失败: " + ex.Message); }
            cached = Classify(chassis, battery);
            Log.Write("电脑类型=" + cached.Label + "（" + cached.Reason + "）chassis=" +
                      string.Join(",", chassis.ConvertAll(t => t.ToString()).ToArray()) +
                      " battery=" + (battery.HasValue ? battery.Value.ToString() : "?"));
            return cached;
        }
    }

    // ---- v2.5 声音设备清理：禁用明显不用的端点，先备份原状态、可一键恢复 ----
    // 铁律：绝不禁用正在用的麦克风/耳机、Voicemeeter 与虚拟线端点；
    // 只动明显不用的（Voicemod 虚拟设备、显示器音箱、CABLE 16ch 多声道口），
    // 不确定的真实设备一律不动。
    public static class EndpointCleanup
    {
        public class Candidate
        {
            public string Id = "";
            public string Name = "";
            public int Flow;
            public int State;
            public string Reason = "";
        }
        public static bool IsProtected(string name, List<string> protectedNames)
        {
            string n = (name ?? "").ToLowerInvariant();
            // 正在用的麦克风/耳机最优先保护
            foreach (string p in protectedNames ?? new List<string>())
                if (!string.IsNullOrEmpty(p) && DeviceMatcher.NamesMatch(name, p)) return true;
            // 明显不用的不保护（16ch 口名字含 Virtual Cable，不能被虚拟线保护误伤）
            if (n.Contains("voicemod") || n.Contains("16ch")) return false;
            if (n.Contains("voicemeeter")) return true;
            if (VirtualDevices.IsLine1(name)) return true;
            if (n.Contains("cable input") || n.Contains("cable output")) return true;
            return false;
        }
        public static string DisableReason(string name, int flow)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (n.Contains("voicemod")) return "Voicemod 虚拟设备，翻译用不到";
            if (n.Contains("16ch")) return "虚拟线 16 声道口，翻译用不到";
            if (flow == CoreAudio.ERender && DeviceMatcher.IsDisplaySpeaker(name))
                return "显示器/HDMI 音箱，外放会回环";
            return "";
        }
        public static List<Candidate> Pick(List<CoreAudio.Endpoint> endpoints,
            List<string> protectedNames)
        {
            var list = new List<Candidate>();
            foreach (CoreAudio.Endpoint e in endpoints ?? new List<CoreAudio.Endpoint>())
            {
                if (e.State != 1) continue; // 只禁用当前启用的；已禁用/未连接不动
                if (IsProtected(e.FriendlyName, protectedNames)) continue;
                string reason = DisableReason(e.FriendlyName, e.Flow);
                if (reason.Length == 0) continue; // 不确定就不动
                list.Add(new Candidate { Id = e.Id, Name = e.FriendlyName, Flow = e.Flow,
                    State = e.State, Reason = reason });
            }
            return list;
        }
        // 备份文件格式：每行 flow \t state \t id \t name，禁用前先写、恢复按此还原
        public static string SerializeBackup(List<Candidate> items)
        {
            var sb = new StringBuilder();
            foreach (Candidate c in items ?? new List<Candidate>())
                sb.Append(c.Flow).Append('\t').Append(c.State).Append('\t')
                  .Append(c.Id).Append('\t').Append(c.Name).Append("\r\n");
            return sb.ToString();
        }
        public static List<Candidate> ParseBackup(string text)
        {
            var list = new List<Candidate>();
            foreach (string line in (text ?? "").Split(new string[] { "\r\n", "\n" },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = line.Split('\t');
                if (parts.Length < 4) continue;
                int flow, state;
                if (!int.TryParse(parts[0], out flow) || !int.TryParse(parts[1], out state)) continue;
                list.Add(new Candidate { Flow = flow, State = state, Id = parts[2], Name = parts[3] });
            }
            return list;
        }
    }

    // ---- v2.5 信号链一键自检诊断 ----
    // 2026-12-08 别人电脑实战教训：声音不通时要逐段定位断在哪一段，
    // 不能只报一个总结果。本类纯逻辑：输入各段检测快照，输出逐项打勾/打叉、
    // 人话断点和修复按钮提示；真机采集与自动修复在 WizardForm.RunSelfCheck。
    public static class SignalChain
    {
        public enum ItemStatus { Pass, Warn, Fail, Pending }
        public class Item
        {
            public string Name = "";
            public ItemStatus Status;
            public string Detail = "";
            public string FixHint = "";
            public string Line()
            {
                string mark = Status == ItemStatus.Pass ? "✔"
                            : Status == ItemStatus.Fail ? "✘" : "⚠";
                string line = mark + " " + Name + "：" + Detail;
                if (Status != ItemStatus.Pass && FixHint.Length > 0) line += "。修法：" + FixHint;
                return line;
            }
        }
        public class AppItem
        {
            public string Label = "";
            public ItemStatus Status;
            public string Detail = "";
        }
        public class Snapshot
        {
            public bool VmConnected;
            public string VmError = "";
            public string MicName = "";
            public bool MicSignalSampled;      // 手动自检时提示说话采样；一键配置后不采样不算问题
            public float MicPeak = -1;
            public string CableRenderName = "";   // SpeechTranslate Messenger输入
            public string CableCaptureName = "";  // 配置保存的 Strip2 输入
            public string Strip2Name = "";        // Strip2 实际读回
            public bool EnglishRouteOk;
            public string EnglishDetail = "";
            public bool OtherRouteOk;
            public string OtherDetail = "";
            public bool A1Ok;
            public string A1Name = "";
            public string A1Detail = "";
            public List<AppItem> Apps = new List<AppItem>();
            public List<string> TranslatorLines = new List<string>();
            public bool TranslatorRunning;
            public List<string> CleanupLines = new List<string>();
        }
        public class Report
        {
            public List<Item> Items = new List<Item>();
            public bool HasFail { get { foreach (Item i in Items) if (i.Status == ItemStatus.Fail) return true; return false; } }
            public bool HasWarn { get { foreach (Item i in Items) if (i.Status == ItemStatus.Warn) return true; return false; } }
            public bool HasPending { get { foreach (Item i in Items) if (i.Status == ItemStatus.Pending) return true; return false; } }
            public bool AllPass { get { return Items.Count > 0 && !HasFail && !HasWarn && !HasPending; } }
            public List<string> Lines()
            {
                var lines = new List<string>();
                foreach (Item i in Items) lines.Add(i.Line());
                return lines;
            }
            public string Summary()
            {
                if (HasFail)
                {
                    var broken = new List<string>();
                    foreach (Item i in Items) if (i.Status == ItemStatus.Fail) broken.Add(i.Name);
                    return "✘ 配置还没完成，信号链断在：" + string.Join("、", broken.ToArray()) +
                           "。按上面每项的修法点对应按钮，修好再点「一键自检诊断」确认";
                }
                if (HasWarn)
                    return "⚠ 配置完成，但有提醒（见上面黄字项），声音大概率能通；想全绿按修法处理后再自检一次";
                if (HasPending)
                    return "✔ 配置完成，信号链自检通过；没打开的应用打开后会自动配置，不用手动改";
                return "✔ 配置完成，信号链自检全部通过";
            }
        }
        private static Item Make(string name, ItemStatus st, string detail, string fix)
        { return new Item { Name = name, Status = st, Detail = detail, FixHint = fix ?? "" }; }

        public static Report Evaluate(Snapshot s)
        {
            var r = new Report();
            if (s == null) s = new Snapshot();
            r.Items.Add(s.VmConnected
                ? Make("Voicemeeter 连接", ItemStatus.Pass, "Banana 已连接", "")
                : Make("Voicemeeter 连接", ItemStatus.Fail,
                       "没连上" + (s.VmError.Length > 0 ? "（" + s.VmError + "）" : ""),
                       "确认 Banana 已安装并打开，再点「一键配置」；还不行重启电脑"));
            if (string.IsNullOrEmpty(s.MicName))
                r.Items.Add(Make("麦克风", ItemStatus.Fail, "没选到真实麦克风",
                    "插好麦克风/耳麦，点「一键配置」重新检测"));
            else if (!s.MicSignalSampled)
                r.Items.Add(Make("麦克风", ItemStatus.Pending,
                    s.MicName + " 已选好；这次没采样说话声，不影响配置",
                    "不放心点「测试麦克风」说一句话确认"));
            else if (s.MicPeak >= 0.02f)
                r.Items.Add(Make("麦克风信号", ItemStatus.Pass,
                    s.MicName + " 有信号（峰值 " + s.MicPeak.ToString("0.00") + "）", ""));
            else
                r.Items.Add(Make("麦克风信号", ItemStatus.Fail,
                    s.MicName + " 没测到信号，中文进不了翻译软件",
                    "确认麦克风没被静音、耳麦插紧，点「测试麦克风」大声说一句；有信号的是别的麦就按提示换"));
            bool pairOk = VirtualDevices.PairConsistent(s.CableRenderName, s.Strip2Name);
            r.Items.Add(pairOk
                ? Make("虚拟线配对", ItemStatus.Pass,
                       s.CableRenderName + " ↔ " + s.Strip2Name + "，两头同一套线", "")
                : Make("虚拟线配对", ItemStatus.Fail,
                       "两头对不上（SpeechTranslate 发到「" + s.CableRenderName +
                       "」，Voicemeeter 英语路在「" + s.Strip2Name + "」等），英文进不了调音台",
                       "点「一键配置」，软件会自动把两头改成同一套线"));
            r.Items.Add(s.EnglishRouteOk
                ? Make("英语路 B1 路由", ItemStatus.Pass, s.EnglishDetail, "")
                : Make("英语路 B1 路由", ItemStatus.Fail, s.EnglishDetail,
                       "点主界面「声音异常？点此重置」或重新点「一键配置」"));
            r.Items.Add(s.OtherRouteOk
                ? Make("对方路 AUX/B2 路由", ItemStatus.Pass, s.OtherDetail, "")
                : Make("对方路 AUX/B2 路由", ItemStatus.Fail, s.OtherDetail,
                       "点主界面「声音异常？点此重置」或重新点「一键配置」"));
            r.Items.Add(s.A1Ok
                ? Make("耳机输出 A1", ItemStatus.Pass, s.A1Name + " 可用", "")
                : Make("耳机输出 A1", ItemStatus.Fail,
                       s.A1Detail.Length > 0 ? s.A1Detail : "A1 设备打不开，耳机里没声音",
                       "点「一键配置」自动改选已连接耳机/音箱；蓝牙耳机先重新连接或换有线"));
            foreach (AppItem app in s.Apps)
                r.Items.Add(Make(app.Label + " 指派", app.Status, app.Detail,
                    app.Status == ItemStatus.Pending ? "打开它后自动配置，不用手动改"
                    : app.Status == ItemStatus.Pass ? ""
                    : "开始通话/播放后等几秒自动重试；还不行点「一键配置」"));
            if (s.TranslatorLines.Count == 0)
                r.Items.Add(Make("SpeechTranslate 设置", ItemStatus.Fail,
                    "四项设备还没确认", "点「一键配置」自动设置，或按使用清单手动设四项"));
            else
                foreach (string line in s.TranslatorLines)
                {
                    string t = line.TrimStart();
                    ItemStatus st = t.StartsWith("✔") ? ItemStatus.Pass
                                  : t.StartsWith("✘") ? ItemStatus.Fail : ItemStatus.Warn;
                    string detail = t.Length > 2 ? t.Substring(2).Trim() : t;
                    r.Items.Add(Make("SpeechTranslate", st, detail,
                        st == ItemStatus.Pass ? "" : "点「一键配置」自动改；改不动按这项提示手动改"));
                }
            foreach (string line in s.CleanupLines)
            {
                string t = line.TrimStart();
                ItemStatus st = t.StartsWith("✔") ? ItemStatus.Pass
                              : t.StartsWith("✘") ? ItemStatus.Fail : ItemStatus.Warn;
                r.Items.Add(Make("声音设备清理", st,
                    t.Length > 2 ? t.Substring(2).Trim() : t,
                    st == ItemStatus.Pass ? "" : "点「一键配置」清理，或点「恢复被禁用的声音设备」还原"));
            }
            if (!s.TranslatorRunning)
                r.Items.Add(Make("SpeechTranslate 运行", ItemStatus.Pending,
                    "还没打开，配置已备好", "打开 SpeechTranslate 后自动生效"));
            return r;
        }
    }

    // 自动设置 SpeechTranslate：只改它的文本配置文件（先备份），不改程序本体，不做界面点击自动化。
    // 正确值：扬声器=用户耳机，Messenger输入=Line 1，Messenger输出=Voicemeeter Out B2，麦克风保持真麦克风不动。
    public static class SpeechTranslateConfig
    {
        public enum Status { Success, AlreadyCorrect, NotFound, NoDeviceNames, Error }
        public class Result
        {
            public Status Status;
            public string Message = "";
            public List<string> Changes = new List<string>();
            public List<string> Candidates = new List<string>();
            public List<string> ChangedFiles = new List<string>();
            public List<string> ItemLines = new List<string>(); // 逐项核对/验证结果
            public string ConfigFile = "";      // 实际写入/读回的配置文件
            public bool StrongEvidence;         // 学习锁定或错误值组合强证据，防改错文件假报成功
        }
        // 期望设置：全部来自本机检测到的真实设备名，不写死任何一台电脑的设备名。
        // SpeakerName 为空表示耳机未连接，扬声器项明确报失败、不硬设。
        public class DesiredSettings
        {
            public string MicName = "";        // 检测到的麦克风 Windows 显示名
            public string SpeakerName = "";    // 检测到的耳机 Windows 显示名
            public string Line1Name = "";      // Line 1 Windows 显示名
            public string OutB2Name = "";      // Voicemeeter Out B2 Windows 显示名
        }
        private static readonly string[] Extensions = new string[]
        { ".json", ".ini", ".xml", ".config", ".txt", ".yaml", ".yml" };
        public const long MaxFileBytes = 2 * 1024 * 1024;

        public static List<Process> FindRunningProcesses()
        {
            var list = new List<Process>();
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    bool match = false;
                    try { match = TranslatorProcess.IsMatch(p.ProcessName); } catch { }
                    if (match) list.Add(p); else p.Dispose();
                }
            }
            catch (Exception ex) { Log.Write("查找 SpeechTranslate 进程失败: " + ex.Message); }
            return list;
        }
        public static bool IsRunning()
        {
            var list = FindRunningProcesses();
            foreach (Process p in list) p.Dispose();
            return list.Count > 0;
        }
        public static string FindExePath()
        {
            foreach (Process p in FindRunningProcesses())
            {
                try
                {
                    string path = p.MainModule.FileName;
                    p.Dispose();
                    if (!string.IsNullOrEmpty(path)) return path;
                }
                catch (Exception ex)
                {
                    Log.Write("读取 SpeechTranslate exe 路径失败: " + ex.Message);
                    p.Dispose();
                }
            }
            return null;
        }

        private static bool IsTranslatorDirName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            return n.Contains("speechtranslate") || n.Contains("语音翻译");
        }
        // 在一批根目录下找名称含 SpeechTranslate/语音翻译 的子文件夹
        // （如 C:\\software\\SpeechTranslatePro，用户真机安装路径）
        public static List<string> FindInstallDirsInRoots(List<string> roots)
        {
            var found = new List<string>();
            foreach (string root in roots ?? new List<string>())
            {
                try
                {
                    if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                    if (IsTranslatorDirName(Path.GetFileName(root.TrimEnd('\\', '/')))) found.Add(root);
                    foreach (string sub in Directory.GetDirectories(root))
                        if (IsTranslatorDirName(Path.GetFileName(sub))) found.Add(sub);
                }
                catch (Exception ex) { Log.Write("扫描安装目录失败 " + root + ": " + ex.Message); }
            }
            return found;
        }
        // 注册表卸载项：DisplayName 含 SpeechTranslate/语音翻译 的 InstallLocation/UninstallString 目录。
        // 进程关闭时拿不到 exe 路径，这是定位安装目录的可靠来源。
        public static List<string> RegistryInstallDirs()
        {
            var dirs = new List<string>();
            string[] subKeys = {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" };
            foreach (RegistryKey hive in new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                foreach (string subKey in subKeys)
                {
                    try
                    {
                        using (RegistryKey uninstall = hive.OpenSubKey(subKey))
                        {
                            if (uninstall == null) continue;
                            foreach (string name in uninstall.GetSubKeyNames())
                            {
                                try
                                {
                                    using (RegistryKey app = uninstall.OpenSubKey(name))
                                    {
                                        if (app == null) continue;
                                        string display = app.GetValue("DisplayName") as string;
                                        if (!IsTranslatorDirName(display)) continue;
                                        string loc = app.GetValue("InstallLocation") as string;
                                        if (!string.IsNullOrEmpty(loc)) dirs.Add(loc.Trim().Trim('"'));
                                        string un = app.GetValue("UninstallString") as string;
                                        if (!string.IsNullOrEmpty(un))
                                        {
                                            string exe = un.Trim();
                                            if (exe.StartsWith("\""))
                                            {
                                                int close = exe.IndexOf('"', 1);
                                                if (close > 1) exe = exe.Substring(1, close - 1);
                                            }
                                            else
                                            {
                                                int sp = exe.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                                                if (sp > 0) exe = exe.Substring(0, sp + 4);
                                            }
                                            string dir = Path.GetDirectoryName(exe);
                                            if (!string.IsNullOrEmpty(dir)) dirs.Add(dir);
                                        }
                                        Log.Write("注册表找到 SpeechTranslate 卸载项：" + display);
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch (Exception ex) { Log.Write("读注册表卸载项失败: " + ex.Message); }
                }
            }
            return dirs;
        }

        public static List<string> CandidateDirs(string exePath)
        {
            var dirs = new List<string>();
            Action<string> add = delegate(string d)
            {
                if (string.IsNullOrEmpty(d)) return;
                d = d.Trim().Trim('"');
                foreach (string old in dirs)
                    if (string.Equals(old, d, StringComparison.OrdinalIgnoreCase)) return;
                if (Directory.Exists(d)) dirs.Add(d);
            };
            if (!string.IsNullOrEmpty(exePath)) add(Path.GetDirectoryName(exePath));
            foreach (string d in RegistryInstallDirs()) add(d);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            // 常见根目录下扫 SpeechTranslate* 子文件夹（含 C:\\software\\SpeechTranslatePro 这类自定义安装）
            var roots = new List<string> {
                @"C:\software", @"D:\software", @"C:\Program Files", @"C:\Program Files (x86)",
                programFiles, programFilesX86,
                Path.Combine(localAppData, "Programs"), localAppData, appData, userProfile,
                @"C:\", @"D:\" };
            foreach (string d in FindInstallDirsInRoots(roots)) add(d);
            add(Path.Combine(programFiles, "SpeechTranslate"));
            add(Path.Combine(programFilesX86, "SpeechTranslate"));
            add(Path.Combine(localAppData, "Programs", "SpeechTranslate"));
            add(Path.Combine(localAppData, "SpeechTranslate"));
            add(Path.Combine(appData, "SpeechTranslate"));
            add(Path.Combine(userProfile, "SpeechTranslate"));
            add(@"C:\SpeechTranslate");
            return dirs;
        }

        // 配置文件不限扩展名（可能是无扩展名或自定义后缀），扫全部小文件；
        // 只跳过明确的二进制（exe/dll/图片/音视频/压缩包等），命中设备名/设置键才改。
        private static readonly string[] BinaryExtensions = new string[]
        { ".exe", ".dll", ".png", ".jpg", ".jpeg", ".gif", ".ico", ".bmp", ".webp",
          ".mp3", ".wav", ".ogg", ".mp4", ".avi", ".mov", ".zip", ".7z", ".rar",
          ".pdf", ".ttf", ".otf", ".woff", ".woff2", ".pdb", ".cache" };
        private static bool IsConfigFile(string path)
        {
            string name = Path.GetFileName(path).ToLowerInvariant();
            if (name.Contains(".bak-")) return false;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            foreach (string e in BinaryExtensions) if (ext == e) return false;
            return true;
        }
        // 内容嗅探：控制字符占比太高的当二进制，不参与匹配/替换
        public static bool LooksLikeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            int control = 0, total = Math.Min(text.Length, 8192);
            for (int i = 0; i < total; i++)
            {
                char ch = text[i];
                if (ch < 32 && ch != '\r' && ch != '\n' && ch != '\t') control++;
                else if (ch == '�') control++;
            }
            return control * 50 < total; // 控制字符 <2%
        }
        public static List<string> ScanCandidateFiles(List<string> dirs)
        {
            var files = new List<string>();
            foreach (string root in dirs)
            {
                var stack = new Stack<KeyValuePair<string, int>>();
                stack.Push(new KeyValuePair<string, int>(root, 0));
                while (stack.Count > 0 && files.Count < 1000)
                {
                    var item = stack.Pop();
                    try
                    {
                        foreach (string f in Directory.GetFiles(item.Key))
                        {
                            if (!IsConfigFile(f)) continue;
                            try { if (new FileInfo(f).Length > MaxFileBytes) continue; } catch { continue; }
                            bool dup = false;
                            foreach (string old in files)
                                if (string.Equals(old, f, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                            if (!dup) files.Add(f);
                        }
                        if (item.Value < 4)
                            foreach (string sub in Directory.GetDirectories(item.Key))
                                stack.Push(new KeyValuePair<string, int>(sub, item.Value + 1));
                    }
                    catch (Exception ex) { Log.Write("扫描配置文件失败 " + item.Key + ": " + ex.Message); }
                }
            }
            return files;
        }

        private static bool ContainsIgnoreCase(string text, string keyword)
        {
            return text != null && text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        public static bool ContainsKnownDeviceString(string text)
        {
            string[] keys = { "voicemod", "nvidia high definition", "out b1", "out b2",
                              "virtual audio cable", "line 1", "麦克风阵列", "microphone array" };
            foreach (string k in keys) if (ContainsIgnoreCase(text, k)) return true;
            return false;
        }
        private static string ReadTextPreservingEncoding(string path, out Encoding encoding, out bool hasBom)
        {
            byte[] bytes = File.ReadAllBytes(path);
            hasBom = false;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            { encoding = new UTF8Encoding(false); hasBom = true; return encoding.GetString(bytes, 3, bytes.Length - 3); }
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            { encoding = Encoding.Unicode; hasBom = true; return encoding.GetString(bytes, 2, bytes.Length - 2); }
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            { encoding = Encoding.BigEndianUnicode; hasBom = true; return encoding.GetString(bytes, 2, bytes.Length - 2); }
            // 无 BOM 的 UTF-16：按零字节位置判断（英文/数字在 UTF-16LE 里奇数位为 0，BE 相反），
            // 不然英文设备名锚点在 GBK 解码下全是空字符、搜不到。
            if (bytes.Length >= 8)
            {
                int sample = Math.Min(bytes.Length, 4096);
                int oddZero = 0, evenZero = 0, pairs = sample / 2;
                for (int i = 0; i + 1 < sample; i += 2)
                {
                    if (bytes[i] == 0 && bytes[i + 1] != 0) evenZero++;
                    if (bytes[i + 1] == 0 && bytes[i] != 0) oddZero++;
                }
                if (oddZero > pairs / 4 && oddZero > evenZero * 4)
                { encoding = Encoding.Unicode; return encoding.GetString(bytes); }
                if (evenZero > pairs / 4 && evenZero > oddZero * 4)
                { encoding = Encoding.BigEndianUnicode; return encoding.GetString(bytes); }
            }
            try
            {
                encoding = new UTF8Encoding(false, true);
                return encoding.GetString(bytes);
            }
            catch
            {
                encoding = Encoding.GetEncoding(936); // GBK 兜底
                return encoding.GetString(bytes);
            }
        }
        private static void WriteTextPreservingEncoding(string path, string text, Encoding encoding, bool hasBom)
        {
            var bytes = new List<byte>();
            if (hasBom)
            {
                if (encoding is UTF8Encoding) bytes.AddRange(new byte[] { 0xEF, 0xBB, 0xBF });
                else if (encoding == Encoding.Unicode) bytes.AddRange(new byte[] { 0xFF, 0xFE });
                else if (encoding == Encoding.BigEndianUnicode) bytes.AddRange(new byte[] { 0xFE, 0xFF });
            }
            bytes.AddRange(encoding.GetBytes(text));
            File.WriteAllBytes(path, bytes.ToArray());
        }

        // 处理单个配置文件：有可替换设备名才备份并写入；没有则不写文件。返回是否改动。
        public static bool ProcessConfigFile(string path, string headphoneDisplayName,
            string line1DisplayName, List<string> changes, out string backupPath)
        {
            var d = new DesiredSettings
            {
                SpeakerName = headphoneDisplayName,
                Line1Name = line1DisplayName,
                OutB2Name = OutB2DisplayName()
            };
            return ProcessConfigFile(path, d, changes, new List<string>(), out backupPath);
        }
        public static bool ProcessConfigFile(string path, DesiredSettings desired,
            List<string> changes, List<string> unrecognized, out string backupPath)
        {
            backupPath = null;
            Encoding encoding; bool hasBom;
            string text = ReadTextPreservingEncoding(path, out encoding, out hasBom);
            if (!LooksLikeText(text)) return false; // 二进制内容不乱写
            var fileChanges = new List<string>();
            string newText = ApplyDesiredSettings(text, desired, fileChanges, unrecognized);
            if (fileChanges.Count == 0 || newText == text) return false;
            backupPath = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            int suffix = 1;
            while (File.Exists(backupPath)) backupPath = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + (suffix++);
            File.Copy(path, backupPath, false);
            try
            {
                var attr = File.GetAttributes(path);
                if ((attr & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(path, attr & ~FileAttributes.ReadOnly);
            }
            catch { }
            WriteTextPreservingEncoding(path, newText, encoding, hasBom);
            changes.AddRange(fileChanges);
            Log.Write("SpeechTranslate 配置已修改 " + path + "，备份 " + backupPath +
                      "，改动：" + string.Join("；", fileChanges.ToArray()));
            return true;
        }


        // ---- 候选文件强证据评分（v1.8 真机教训：改了别的文件读回全对是假阳性）----
        // 真实配置文件应同时包含设置页现状的错误值组合（Voicemod 麦、显示器音箱、
        // Messenger输出 Out B1 等）；只有正确值的另一份文件证据弱，不能抢先被选。
        public class CandidateEvidence
        {
            public string Path = "";
            public int FieldScore;      // 识别出的设备字段数 0-4
            public int WrongCount;      // 当前值明确错误的设备字段数
            public int ComboScore;      // 错误值组合命中分
            public bool Learned;        // 诊断学习锁定路径
            public DateTime Modified;
            public string Hash = "";
            public List<string> HitValues = new List<string>();
            public int TotalScore
            {
                get { return (Learned ? 100000 : 0) + WrongCount * 1000 + ComboScore * 10 + FieldScore * 100; }
            }
            public bool Strong
            {
                get { return Learned || WrongCount >= 2 || (FieldScore >= 4 && WrongCount >= 1); }
            }
        }
        public static CandidateEvidence EvaluateCandidate(string path, string text,
            DesiredSettings desired, bool learned)
        {
            var ev = new CandidateEvidence { Path = path, Learned = learned };
            try { ev.Modified = File.GetLastWriteTime(path); } catch { }
            try { ev.Hash = FileHash(path); } catch { }
            var seen = new HashSet<SettingId>();
            foreach (KeyValueHit h in FindKeyValues(text))
            {
                if (h.Id != SettingId.Mic && h.Id != SettingId.Speaker &&
                    h.Id != SettingId.MessengerInput && h.Id != SettingId.MessengerOutput) continue;
                if (!seen.Add(h.Id)) continue;
                ev.FieldScore++;
                ev.HitValues.Add(SettingLabel(h.Id) + "=" + h.Value);
                if (!IsValueCorrect(h.Id, h.Value, desired)) ev.WrongCount++;
                string v = h.Value.ToLowerInvariant();
                if (h.Id == SettingId.Mic && v.Contains("voicemod")) ev.ComboScore += 30;
                if (h.Id == SettingId.Speaker && (v.Contains("cq27g2s") || v.Contains("nvidia") ||
                    v.Contains("hdmi") || v.Contains("display"))) ev.ComboScore += 30;
                if (h.Id == SettingId.MessengerOutput && v.Contains("out b1")) ev.ComboScore += 30;
                if (h.Id == SettingId.MessengerInput && v.Contains("voicemod")) ev.ComboScore += 20;
                if (h.Id == SettingId.MessengerInput && v.Contains("line 1")) ev.ComboScore += 5;
            }
            if (ev.WrongCount >= 3) ev.ComboScore += 50; // 错误组合齐全，强证据
            return ev;
        }
        // 选文件：学习锁定 > 错误组合强证据 > 字段数；多份候选且无强证据时返回 null 不乱写
        public static CandidateEvidence ChooseBestCandidate(List<CandidateEvidence> list, out string reason)
        {
            reason = "";
            CandidateEvidence best = null;
            foreach (CandidateEvidence ev in list)
            {
                if (ev.FieldScore == 0) continue;
                if (best == null || ev.TotalScore > best.TotalScore ||
                    (ev.TotalScore == best.TotalScore && ev.Modified > best.Modified)) best = ev;
            }
            if (best == null) { reason = "没有候选文件识别出设备字段"; return null; }
            if (best.Strong) return best;
            int plausible = 0;
            foreach (CandidateEvidence ev in list) if (ev.FieldScore >= 3) plausible++;
            if (plausible > 1)
            { reason = "多份候选且没有错误值组合强证据，怕改错文件"; return null; }
            if (best.FieldScore >= 4) return best; // 唯一一份四字段齐全
            reason = "候选证据不足（识别 " + best.FieldScore + "/4 字段、错误值 " + best.WrongCount + " 项）";
            return null;
        }
        public static string FileHash(string path)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                byte[] h = sha.ComputeHash(fs);
                var sb = new StringBuilder();
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
        // 诊断学习快照：候选目录 + AppData 浅层文件，记录哈希与修改时间
        public static Dictionary<string, string> SnapshotCandidates()
        {
            var snap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var dirs = CandidateDirs(FindExePath());
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (string root in new string[] { appData, localAppData })
            {
                try
                {
                    if (Directory.Exists(root))
                        foreach (string sub in Directory.GetDirectories(root)) dirs.Add(sub);
                }
                catch { }
            }
            foreach (string file in ScanCandidateFiles(dirs))
            {
                try
                {
                    var fi = new FileInfo(file);
                    snap[file] = FileHash(file) + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
                }
                catch { }
                if (snap.Count >= 5000) break;
            }
            return snap;
        }
        public static List<string> DiffSnapshots(Dictionary<string, string> before,
            Dictionary<string, string> after)
        {
            var changed = new List<string>();
            foreach (var kv in after)
            {
                string old;
                if (!before.TryGetValue(kv.Key, out old) || old != kv.Value) changed.Add(kv.Key);
            }
            return changed;
        }
        // 变化文件里挑真实配置：含设备字段最多的一份；并列第一无法区分就返回 null
        public static string PickLearnedConfig(List<string> changed)
        {
            string best = null; int bestScore = -1; bool tie = false;
            foreach (string file in changed)
            {
                int score = 0;
                try
                {
                    Encoding enc; bool bom;
                    string text = ReadTextPreservingEncoding(file, out enc, out bom);
                    if (LooksLikeText(text)) score = DeviceFieldScore(text) * 100 +
                        (ContainsKnownDeviceString(text) ? 10 : 0);
                }
                catch { }
                Log.Write("  学习候选 " + file + " 评分 " + score);
                if (score > bestScore) { bestScore = score; best = file; tie = false; }
                else if (score == bestScore && score > 0) tie = true;
            }
            if (best == null || bestScore <= 0 || tie) return null;
            return best;
        }

        public static Result Configure(string headphoneDisplayName, string line1DisplayName)
        {
            return Configure(new DesiredSettings
            {
                SpeakerName = headphoneDisplayName,
                Line1Name = line1DisplayName,
                OutB2Name = OutB2DisplayName()
            });
        }
        // 一次性核对并设好全部设置：四设备项 + 语音识别/文字翻译/TTS类型（能识别才改）。
        // 写完重新读配置文件逐项验证，ItemLines 逐项汇报。
        public static Result Configure(DesiredSettings desired) { return Configure(desired, ""); }
        public static Result Configure(DesiredSettings desired, string learnedPath)
        {
            var result = new Result();
            try
            {
                string exePath = FindExePath();
                Log.Write("自动设置 SpeechTranslate：exe=" + (exePath ?? "(未运行/拿不到)") +
                          " 麦克风=" + desired.MicName + " 耳机=" + desired.SpeakerName +
                          " Line1=" + desired.Line1Name + " OutB2=" + desired.OutB2Name);
                var dirs = CandidateDirs(exePath);
                foreach (string d in dirs) Log.Write("  候选目录：" + d);
                result.Candidates = ScanCandidateFiles(dirs);
                if (!string.IsNullOrEmpty(learnedPath) && File.Exists(learnedPath) &&
                    !result.Candidates.Contains(learnedPath))
                    result.Candidates.Insert(0, learnedPath);
                foreach (string f in result.Candidates) Log.Write("  候选配置文件：" + f);
                if (result.Candidates.Count == 0)
                {
                    result.Status = Status.NotFound;
                    result.Message = "没找到翻译软件的配置文件，没有乱改。点「导出诊断日志」把日志发给我们，或按使用清单手动设四项";
                    result.ItemLines.Add("⚠ 翻译软件配置文件没找到，没有乱改");
                    Log.Write("自动设置 SpeechTranslate：" + result.Message);
                    return result;
                }
                // 选文件靠强证据：学习锁定路径，或同时包含设置页现状错误值组合
                // （Voicemod 麦/显示器音箱/Out B1 等）的那份。证据不足不写，
                // 避免改了别的文件读回全对假报成功（v1.7 真机假阳性）。
                var evidences = new List<CandidateEvidence>();
                foreach (string file in result.Candidates)
                {
                    try
                    {
                        Encoding enc; bool bom;
                        string text = ReadTextPreservingEncoding(file, out enc, out bom);
                        if (!LooksLikeText(text)) continue;
                        bool learned = !string.IsNullOrEmpty(learnedPath) &&
                            string.Equals(file, learnedPath, StringComparison.OrdinalIgnoreCase);
                        var ev = EvaluateCandidate(file, text, desired, learned);
                        evidences.Add(ev);
                        Log.Write("  候选证据 字段" + ev.FieldScore + "/4 错误值" + ev.WrongCount +
                                  " 组合分" + ev.ComboScore + (learned ? " 学习锁定" : "") +
                                  " 修改=" + ev.Modified.ToString("yyyy-MM-dd HH:mm:ss") +
                                  " 哈希=" + (ev.Hash.Length > 12 ? ev.Hash.Substring(0, 12) : ev.Hash) +
                                  "：" + file + " 命中=[" + string.Join("; ", ev.HitValues.ToArray()) + "]" +
                                  " 键名样本=[" + string.Join(", ", ExtractKeySamples(text, 24).ToArray()) + "]");
                    }
                    catch (Exception ex) { Log.Write("读取候选配置失败 " + file + ": " + ex.Message); }
                }
                string chooseReason;
                CandidateEvidence bestEv = ChooseBestCandidate(evidences, out chooseReason);
                if (bestEv == null)
                {
                    result.Status = Status.NoDeviceNames;
                    result.Message = "没锁定翻译软件真实配置文件，没有乱改（" + chooseReason +
                        "）。请点「学习翻译软件配置位置」按提示改一项，锁定后再一键配置";
                    result.ItemLines.Add("⚠ 没锁定真实配置文件，没有乱改，请用「学习翻译软件配置位置」");
                    Log.Write("自动设置 SpeechTranslate：" + result.Message);
                    return result;
                }
                string bestFile = bestEv.Path;
                result.ConfigFile = bestFile;
                result.StrongEvidence = bestEv.Strong;
                Log.Write("选定配置文件（字段" + bestEv.FieldScore + "/4 错误值" + bestEv.WrongCount +
                          " 强证据=" + bestEv.Strong + "）：" + bestFile);
                var unrecognized = new List<string>();
                {
                    string backup;
                    var changes = new List<string>();
                    try
                    {
                        if (ProcessConfigFile(bestFile, desired, changes, unrecognized, out backup))
                        {
                            result.ChangedFiles.Add(bestFile);
                            result.Changes.AddRange(changes);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Write("修改 SpeechTranslate 配置失败 " + bestFile + ": " + ex.Message);
                        result.Status = Status.Error;
                        result.Message = "改翻译软件配置没成功，没有乱改。点「导出诊断日志」把日志发给我们，或按使用清单手动设四项";
                        return result;
                    }
                }
                foreach (string u in unrecognized) Log.Write("  未自动设置：" + u);
                // 写完重新读回，按字段逐项验证；四项设备全对才算成功，任一项不对明确报哪项
                {
                    Encoding enc; bool bom;
                    string after = ReadTextPreservingEncoding(bestFile, out enc, out bom);
                    result.ItemLines.AddRange(VerifySettings(after, desired));
                    Log.Write("SpeechTranslate 读回验证 " + bestFile + "：");
                    foreach (string line in result.ItemLines) Log.Write("  " + line);
                }
                var failedItems = FailedDeviceItems(result.ItemLines);
                if (failedItems.Count == 0 && result.ChangedFiles.Count > 0)
                {
                    result.Status = Status.Success;
                    result.Message = "翻译软件四项设备已写入真实配置文件并读回全对（改了 " + result.Changes.Count +
                        " 处，原配置已备份；文件：" + Path.GetFileName(bestFile) + "，请打开设置页确认）";
                }
                else if (failedItems.Count == 0)
                {
                    result.Status = Status.AlreadyCorrect;
                    result.Message = "翻译软件真实配置文件四项已是正确值，读回全对，不用改（文件：" +
                        Path.GetFileName(bestFile) + "，请打开设置页确认）";
                }
                else
                {
                    result.Status = Status.Error;
                    result.Message = "翻译软件还有没设好的：" + string.Join("、", failedItems.ToArray()) +
                        "。点「导出诊断日志」把日志发给我们，或按使用清单手动核对";
                }
                Log.Write("自动设置 SpeechTranslate 结果：" + result.Status + " " + result.Message);
                return result;
            }
            catch (Exception ex)
            {
                Log.Write("自动设置 SpeechTranslate 出错: " + ex.Message);
                result.Status = Status.Error;
                result.Message = "自动设置翻译软件没成功，没有乱改。点「导出诊断日志」把日志发给我们，或按使用清单手动设四项";
                return result;
            }
        }

        // ---- 键值级核对：无论当前是什么值，识别出键就核对并设对；识别不了的键/值不瞎改 ----
        public enum SettingId { Mic, Speaker, MessengerInput, MessengerOutput, Recognition, TextTranslation, TtsType }
        public class KeyValueHit
        {
            public SettingId Id;
            public string Key = "";
            public string Value = "";       // 解转义后的值
            public int ValueStart;          // 原文中的值起始位置
            public int ValueLength;         // 原文中的值长度
        }
        private static string NormalizeKey(string key)
        {
            if (key == null) return "";
            var sb = new StringBuilder();
            foreach (char ch in key.ToLowerInvariant())
                if (char.IsLetterOrDigit(ch) || ch > 127) sb.Append(ch);
            return sb.ToString();
        }
        // 强键名分类：键名本身能明确判定字段才返回 true。
        // 裸 input/output 这类含糊键不在这里判，靠 FindKeyValues 的上下文邻近定位。
        public static bool TryClassifyKey(string key, out SettingId id)
        {
            id = SettingId.Mic;
            string k = NormalizeKey(UnescapeJson(key ?? ""));
            if (k.Length == 0) return false;
            bool messenger = k.Contains("messenger") || k.Contains("meeting") ||
                k.Contains("remote") || k.Contains("calldevice") || k.Contains("virtualdevice");
            if (messenger && (k.Contains("input") || k.Contains("输入") || k.EndsWith("in")))
            { id = SettingId.MessengerInput; return true; }
            if (messenger && (k.Contains("output") || k.Contains("输出") || k.EndsWith("out")))
            { id = SettingId.MessengerOutput; return true; }
            if (k.Contains("语音识别") || k.Contains("speechrecognition") || k.Contains("recognition") ||
                k.Contains("recognizer") || k.Contains("识别引擎") || k.Contains("识别类型") ||
                k == "asr" || k == "stt" || k.Contains("speech2text"))
            { id = SettingId.Recognition; return true; }
            if (k.Contains("文字翻译") || k.Contains("texttranslation") || k.Contains("texttranslate") ||
                k.Contains("翻译引擎") || k.Contains("翻译类型") || k.Contains("translateengine") ||
                k.Contains("translationengine"))
            { id = SettingId.TextTranslation; return true; }
            if ((k.Contains("tts") || k.Contains("语音合成")) && (k.Contains("类型") || k.Contains("type") ||
                k.Contains("engine") || k.Contains("provider") || k == "tts" || k.Contains("合成引擎")))
            { id = SettingId.TtsType; return true; }
            if (!messenger && (k.Contains("麦克风") || k.Contains("话筒") || k.Contains("录音") ||
                k.Contains("收音") || k.Contains("microphone") || k.Contains("mic") ||
                k.Contains("capture") || k.Contains("record") || k.Contains("maikefeng") ||
                k.Contains("voiceinput") || k.Contains("audioindevice")))
            { id = SettingId.Mic; return true; }
            if (!messenger && (k.Contains("扬声器") || k.Contains("speaker") || k.Contains("playback") ||
                k.Contains("render") || k.Contains("headphone") || k.Contains("earphone") ||
                k.Contains("yangshengqi") || k == "spk" || k.Contains("spkdevice")))
            { id = SettingId.Speaker; return true; }
            return false;
        }
        // 含糊键：input/output/in/out/输入/输出/输入设备/输出设备/inputdevice/outputdevice。
        // 只有上下文能证明它属于 Messenger 时才判（见 FindKeyValues），否则不认、不写。
        private static bool TryClassifyAmbiguousKey(string key, out SettingId id)
        {
            id = SettingId.MessengerInput;
            string k = NormalizeKey(UnescapeJson(key ?? ""));
            if (k == "input" || k == "in" || k == "输入" || k == "输入设备" || k == "inputdevice" ||
                k == "audioinput" || k == "inputdev" || k == "indev" || k == "devicein" || k == "voicein")
            { id = SettingId.MessengerInput; return true; }
            if (k == "output" || k == "out" || k == "输出" || k == "输出设备" || k == "outputdevice" ||
                k == "audiooutput" || k == "outputdev" || k == "outdev" || k == "deviceout" || k == "voiceout")
            { id = SettingId.MessengerOutput; return true; }
            return false;
        }
        public static string SettingLabel(SettingId id)
        {
            switch (id)
            {
                case SettingId.Mic: return "麦克风";
                case SettingId.Speaker: return "扬声器";
                case SettingId.MessengerInput: return "Messenger输入设备";
                case SettingId.MessengerOutput: return "Messenger输出设备";
                case SettingId.Recognition: return "语音识别";
                case SettingId.TextTranslation: return "文字翻译";
                default: return "TTS类型";
            }
        }
        private static string UnescapeJson(string v)
        {
            if (v == null || !v.Contains("\\u")) return v;
            return System.Text.RegularExpressions.Regex.Replace(v, @"\\u([0-9a-fA-F]{4})",
                m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
        }
        // 扫描 JSON / INI / YAML / XML 键值，返回能明确识别的设置项及其值位置。
        // 两遍判定：先强键名；裸 input/output 等含糊键只在上下文能证明属于 Messenger 时才认——
        // 键前方近处有 messenger 段名（如 "messenger": {"input": ...}），
        // 或文件里麦克风+扬声器键齐全（四字段结构，剩下的 input/output 就是 Messenger 两项）。
        // 证明不了的含糊键直接丢弃，绝不靠全文字符串替换猜字段。
        public static List<KeyValueHit> FindKeyValues(string text)
        {
            var hits = new List<KeyValueHit>();
            if (string.IsNullOrEmpty(text)) return hits;
            var patterns = new string[]
            {
                @"""(?<key>[^""\r\n]{1,60})""\s*:\s*""(?<val>[^""\r\n]*)""",                 // JSON
                @"(?m)^[ \t]*(?<key>[A-Za-z0-9_\-\.一-鿿 ]{1,60}?)[ \t]*[:=][ \t]*""?(?<val>[^""\r\n;]*)""?[ \t\r]*$", // INI/YAML
                @"""(?<key>[^""\r\n]{1,60})""\s*:\s*(?<val>-?\d+(\.\d+)?|true|false)\b", // JSON 数字/布尔值（识别不了不瞎改）
                @"<(?<key>[A-Za-z0-9_\-\.一-鿿]{1,60})>(?<val>[^<>\r\n]*)</\k<key>>",        // XML 元素
                @"(?<key>[A-Za-z0-9_\-\.一-鿿]{1,60})[ \t]*=[ \t]*""(?<val>[^""\r\n]*)""",  // XML 属性
            };
            var strong = new List<KeyValueHit>();
            var ambiguous = new List<KeyValueHit>();
            foreach (string pattern in patterns)
            {
                foreach (System.Text.RegularExpressions.Match m in
                    System.Text.RegularExpressions.Regex.Matches(text, pattern))
                {
                    var keyGroup = m.Groups["key"];
                    var valGroup = m.Groups["val"];
                    SettingId id;
                    bool isStrong = TryClassifyKey(keyGroup.Value, out id);
                    if (!isStrong && !TryClassifyAmbiguousKey(keyGroup.Value, out id)) continue;
                    bool dup = false;
                    foreach (KeyValueHit h in strong) if (h.ValueStart == valGroup.Index) { dup = true; break; }
                    if (!dup) foreach (KeyValueHit h in ambiguous) if (h.ValueStart == valGroup.Index) { dup = true; break; }
                    if (dup) continue;
                    var hit = new KeyValueHit
                    {
                        Id = id, Key = UnescapeJson(keyGroup.Value.Trim()),
                        Value = UnescapeJson(valGroup.Value.Trim()),
                        ValueStart = valGroup.Index, ValueLength = valGroup.Length
                    };
                    if (isStrong) strong.Add(hit); else ambiguous.Add(hit);
                }
            }
            hits.AddRange(strong);
            bool hasMic = false, hasSpeaker = false;
            foreach (KeyValueHit h in strong)
            {
                if (h.Id == SettingId.Mic) hasMic = true;
                if (h.Id == SettingId.Speaker) hasSpeaker = true;
            }
            bool hasMsgIn = false, hasMsgOut = false;
            foreach (KeyValueHit h in strong)
            {
                if (h.Id == SettingId.MessengerInput) hasMsgIn = true;
                if (h.Id == SettingId.MessengerOutput) hasMsgOut = true;
            }
            foreach (KeyValueHit h in ambiguous)
            {
                // 四字段聚集只缺麦克风时，剩下的 input/inputDevice 字段就是麦克风
                // （Messenger输入已有强键认出，不能再把这个 input 串到 Messenger输入上）
                if (h.Id == SettingId.MessengerInput && !hasMic && hasSpeaker && hasMsgIn && hasMsgOut)
                { h.Id = SettingId.Mic; h.Key = h.Key + "(剩余字段推断)"; hits.Add(h); hasMic = true; continue; }
                // 上下文邻近：键前方 300 字符内最近出现 messenger，且其后没有别的强字段键打断
                int from = Math.Max(0, h.ValueStart - 300);
                string before = text.Substring(from, h.ValueStart - from).ToLowerInvariant();
                int msgAt = before.LastIndexOf("messenger", StringComparison.Ordinal);
                bool messengerContext = msgAt >= 0;
                if (messengerContext)
                {
                    string between = before.Substring(msgAt);
                    if (between.Contains("microphone") || between.Contains("speaker") ||
                        between.Contains("麦克风") || between.Contains("扬声器"))
                        messengerContext = false;
                }
                if (messengerContext || (hasMic && hasSpeaker)) hits.Add(h);
                // 证明不了：丢弃，不写
            }
            // 键名认不全时，用设备值本身+字段顺序多信号推断缺失字段（真实配置键名未知，
            // v1.5 只认键名导致一份都认不出）。推断把握不足就不加，绝不乱写。
            var present = new HashSet<SettingId>();
            foreach (KeyValueHit h in hits) present.Add(h.Id);
            if (present.Count < 4)
                foreach (KeyValueHit h in InferDeviceHits(text, present)) hits.Add(h);
            present.Clear();
            foreach (KeyValueHit h in hits) present.Add(h.Id);
            if (!present.Contains(SettingId.Mic) && present.Contains(SettingId.Speaker) &&
                present.Contains(SettingId.MessengerInput) && present.Contains(SettingId.MessengerOutput))
            {
                KeyValueHit remain = InferRemainingMicHit(text, hits);
                if (remain != null) hits.Add(remain);
            }
            hits.Sort((a, b) => a.ValueStart.CompareTo(b.ValueStart));
            return hits;
        }
        // 按设备值分类：值本身能明确判定属于哪一项才返回
        public static bool TryClassifyDeviceValue(string value, out SettingId id, out int score)
        {
            id = SettingId.Mic; score = 0;
            if (string.IsNullOrEmpty(value)) return false;
            string v = UnescapeJson(value.Trim()).ToLowerInvariant();
            if (v.Contains("out b1") || v.Contains("out b2")) { id = SettingId.MessengerOutput; score = 100; return true; }
            if (v.Contains("voicemeeter") && v.Contains("out")) { id = SettingId.MessengerOutput; score = 90; return true; }
            if (v.Contains("line 1") || v.Contains("virtual audio cable") || v.Contains("cable output") || v.Contains("cable input") || v.Contains("vb-audio virtual cable"))
            { id = SettingId.MessengerInput; score = 100; return true; }
            if (v.Contains("voicemod") && (v.Contains("线路") || v.Contains("line")))
            { id = SettingId.MessengerInput; score = 95; return true; }
            if (v.Contains("麦克风阵列") || v.Contains("microphone array")) { id = SettingId.Mic; score = 100; return true; }
            if (v.Contains("麦克风") || v.Contains("microphone")) { id = SettingId.Mic; score = 90; return true; }
            if (v.Contains("speaker") || v.Contains("扬声器") || v.Contains("耳机") ||
                v.Contains("headphone") || v.Contains("headset") || v.Contains("earphone") || v.Contains("edifier"))
            { id = SettingId.Speaker; score = 90; return true; }
            if (v.Contains("nvidia") || v.Contains("hdmi") || v.Contains("display audio"))
            { id = SettingId.Speaker; score = 80; return true; }
            return false;
        }
        private class ValueOccurrence
        {
            public SettingId Id; public string Value = ""; public int Start; public int Length; public int Score;
        }
        private static List<ValueOccurrence> ExtractDeviceValues(string text)
        {
            var occs = new List<ValueOccurrence>();
            var seenStarts = new HashSet<int>();
            Action<string, int, int> add = (raw, start, len) =>
            {
                if (seenStarts.Contains(start)) return;
                SettingId id; int score;
                string val = UnescapeJson((raw ?? "").Trim());
                if (!TryClassifyDeviceValue(val, out id, out score)) return;
                seenStarts.Add(start);
                occs.Add(new ValueOccurrence { Id = id, Value = val, Start = start, Length = len, Score = score });
            };
            // JSON/带引号的字符串值（跳过后面跟冒号的键）
            foreach (System.Text.RegularExpressions.Match m in
                System.Text.RegularExpressions.Regex.Matches(text, @"""(?<val>[^""\r\n]{2,140})"""))
            {
                int after = m.Index + m.Length;
                while (after < text.Length && (text[after] == ' ' || text[after] == '\t')) after++;
                if (after < text.Length && text[after] == ':') continue; // 这是键不是值
                add(m.Groups["val"].Value, m.Groups["val"].Index, m.Groups["val"].Length);
            }
            // INI/YAML 无引号值
            foreach (System.Text.RegularExpressions.Match m in
                System.Text.RegularExpressions.Regex.Matches(text,
                    @"(?m)^[ \t]*[^\r\n:=]{1,60}[:=][ \t]*(?<val>[^\r\n;]{2,140})$"))
            {
                string raw = m.Groups["val"].Value.Trim().Trim('"');
                int start = text.IndexOf(raw, m.Groups["val"].Index, StringComparison.Ordinal);
                if (start >= 0) add(raw, start, raw.Length);
            }
            // XML 文本
            foreach (System.Text.RegularExpressions.Match m in
                System.Text.RegularExpressions.Regex.Matches(text, @">(?<val>[^<>\r\n]{2,140})<"))
            {
                string raw = m.Groups["val"].Value.Trim();
                int start = text.IndexOf(raw, m.Groups["val"].Index, StringComparison.Ordinal);
                if (start >= 0) add(raw, start, raw.Length);
            }
            occs.Sort((a, b) => a.Start.CompareTo(b.Start));
            return occs;
        }
        // 多信号推断缺失的设备字段：设备值分类 + 四项聚集在近处 + 设置页顺序
        // （麦克风→扬声器→Messenger输入→Messenger输出）。至少认出 3 项且含 Messenger
        // 锚点才采用；同类候选太多（像设备下拉选项列表）判定含糊，放弃推断不乱写。
        public static List<KeyValueHit> InferDeviceHits(string text, HashSet<SettingId> present)
        {
            var result = new List<KeyValueHit>();
            var occs = ExtractDeviceValues(text);
            var missing = new List<SettingId>();
            foreach (SettingId id in new SettingId[] { SettingId.Mic, SettingId.Speaker,
                SettingId.MessengerInput, SettingId.MessengerOutput })
                if (!present.Contains(id)) missing.Add(id);
            if (missing.Count == 0 || occs.Count == 0) return result;
            var byField = new Dictionary<SettingId, List<ValueOccurrence>>();
            foreach (SettingId id in missing)
            {
                byField[id] = new List<ValueOccurrence>();
                foreach (ValueOccurrence o in occs) if (o.Id == id) byField[id].Add(o);
            }
            List<ValueOccurrence> best = null; int bestScore = -1;
            var chosen = new List<ValueOccurrence>();
            Action<int> search = null;
            search = idx =>
            {
                if (idx == missing.Count)
                {
                    int presentDevices = 4 - missing.Count;
                    if (presentDevices + chosen.Count < 3) return;
                    bool anchor = present.Contains(SettingId.MessengerInput) ||
                                  present.Contains(SettingId.MessengerOutput);
                    foreach (ValueOccurrence o in chosen)
                        if (o.Id == SettingId.MessengerInput || o.Id == SettingId.MessengerOutput) anchor = true;
                    if (!anchor) return;
                    int min = int.MaxValue, max = int.MinValue, score = 0;
                    foreach (ValueOccurrence o in chosen)
                    { min = Math.Min(min, o.Start); max = Math.Max(max, o.Start); score += o.Score; }
                    if (max - min > 5000) return;
                    // 同类候选在聚集范围内太多，多半是设备选项列表，不是当前设置
                    foreach (ValueOccurrence o in chosen)
                    {
                        var distinct = new HashSet<string>();
                        foreach (ValueOccurrence c in occs)
                            if (c.Id == o.Id && c.Start >= min - 500 && c.Start <= max + 500)
                                distinct.Add(c.Value.ToLowerInvariant());
                        if (distinct.Count > 2) return;
                    }
                    // 顺序加分：按设置页顺序出现更可信
                    var ordered = new List<ValueOccurrence>(chosen);
                    ordered.Sort((a, b) => a.Start.CompareTo(b.Start));
                    for (int i = 1; i < ordered.Count; i++)
                        if ((int)ordered[i].Id > (int)ordered[i - 1].Id) score += 15;
                    score += (4 - missing.Count) * 80; // 已识别字段也是聚集证据
                    if (score > bestScore) { bestScore = score; best = new List<ValueOccurrence>(chosen); }
                    return;
                }
                search(idx + 1); // 该字段不推断
                foreach (ValueOccurrence o in byField[missing[idx]])
                {
                    bool clash = false;
                    foreach (ValueOccurrence c in chosen) if (c.Start == o.Start) clash = true;
                    if (clash) continue;
                    chosen.Add(o); search(idx + 1); chosen.RemoveAt(chosen.Count - 1);
                }
            };
            search(0);
            if (best == null || bestScore < 240) return result;
            foreach (ValueOccurrence o in best)
                result.Add(new KeyValueHit
                {
                    Id = o.Id, Key = "(按设备值推断)", Value = o.Value,
                    ValueStart = o.Start, ValueLength = o.Length
                });
            return result;
        }

        // 四字段聚集里扬声器+Messenger输入+Messenger输出都已识别、只缺麦克风时，
        // 聚集附近剩余的那个设备值字段就是麦克风（键名认不出、值也分类不了时靠排除法）。
        // 候选必须唯一（或扬声器之前唯一），多个候选像设备选项列表就放弃，绝不乱写。
        public static KeyValueHit InferRemainingMicHit(string text, List<KeyValueHit> hits)
        {
            int min = int.MaxValue, max = int.MinValue, speakerAt = -1;
            var taken = new HashSet<int>();
            foreach (KeyValueHit h in hits)
            {
                taken.Add(h.ValueStart);
                if (h.Id == SettingId.Speaker) speakerAt = h.ValueStart;
                if (h.Id == SettingId.Speaker || h.Id == SettingId.MessengerInput ||
                    h.Id == SettingId.MessengerOutput)
                { min = Math.Min(min, h.ValueStart); max = Math.Max(max, h.ValueStart); }
            }
            if (speakerAt < 0 || min == int.MaxValue) return null;
            var candidates = new List<KeyValueHit>();
            var seenStarts = new HashSet<int>();
            Action<string, int, int> consider = (raw, start, len) =>
            {
                if (taken.Contains(start) || seenStarts.Contains(start)) return;
                if (start < min - 3000 || start > max + 3000) return;
                string val = UnescapeJson((raw ?? "").Trim());
                if (!LooksLikeRemainingDeviceValue(val)) return;
                seenStarts.Add(start);
                candidates.Add(new KeyValueHit
                {
                    Id = SettingId.Mic, Key = "(剩余字段推断)", Value = val,
                    ValueStart = start, ValueLength = len
                });
            };
            foreach (System.Text.RegularExpressions.Match m in
                System.Text.RegularExpressions.Regex.Matches(text, @"""(?<val>[^""\r\n]{2,140})"""))
            {
                int after = m.Index + m.Length;
                while (after < text.Length && (text[after] == ' ' || text[after] == '\t')) after++;
                if (after < text.Length && text[after] == ':') continue; // 键不是值
                consider(m.Groups["val"].Value, m.Groups["val"].Index, m.Groups["val"].Length);
            }
            foreach (System.Text.RegularExpressions.Match m in
                System.Text.RegularExpressions.Regex.Matches(text,
                    @"(?m)^[ \t]*[^\r\n:=]{1,60}[:=][ \t]*(?<val>[^\r\n;]{2,140})$"))
            {
                string raw = m.Groups["val"].Value.Trim().Trim('"');
                int start = text.IndexOf(raw, m.Groups["val"].Index, StringComparison.Ordinal);
                if (start >= 0) consider(raw, start, raw.Length);
            }
            foreach (System.Text.RegularExpressions.Match m in
                System.Text.RegularExpressions.Regex.Matches(text, @">(?<val>[^<>\r\n]{2,140})<"))
            {
                string raw = m.Groups["val"].Value.Trim();
                int start = text.IndexOf(raw, m.Groups["val"].Index, StringComparison.Ordinal);
                if (start >= 0) consider(raw, start, raw.Length);
            }
            if (candidates.Count == 0) return null;
            if (candidates.Count == 1) return candidates[0];
            // 设置页顺序麦克风在扬声器之前：扬声器之前唯一候选才采用
            var beforeSpeaker = new List<KeyValueHit>();
            foreach (KeyValueHit c in candidates)
                if (c.ValueStart < speakerAt && speakerAt - c.ValueStart <= 3000) beforeSpeaker.Add(c);
            return beforeSpeaker.Count == 1 ? beforeSpeaker[0] : null;
        }
        private static bool LooksLikeRemainingDeviceValue(string val)
        {
            if (string.IsNullOrEmpty(val) || val.Length < 3 || val.Length > 140) return false;
            if (LooksLikeDeviceId(val) || IsNumericOrBool(val)) return false;
            string v = val.ToLowerInvariant();
            // 已能分类成扬声器/Messenger 两项的值不是剩余麦克风（重复值/选项列表）
            SettingId cid; int cscore;
            if (TryClassifyDeviceValue(val, out cid, out cscore) && cid != SettingId.Mic) return false;
            string[] notDevice = { "本地", "在线", "微软", "正常", "仿真", "男声", "女声",
                "中文", "英语", "英文", "local", "online", "cloud", "microsoft", "google",
                "http", "://", ".exe", ".dll", "true", "false" };
            foreach (string w in notDevice) if (v.Contains(w)) return false;
            // 设备名信号：括号后缀、音频/设备关键词、常见厂商/虚拟设备词
            string[] deviceWords = { "audio", "device", "mic", "usb", "realtek", "intel",
                "voicemod", "voicemeeter", "cable", "麦", "话筒", "录音", "声卡", "耳机",
                "扬声器", "音箱", "阵列", "智音", "wdm", "wasapi" };
            foreach (string w in deviceWords) if (v.Contains(w)) return true;
            return val.Contains("(") && val.Contains(")");
        }
        // 候选文件键名样本（只记键名不记值），诊断日志用
        public static List<string> ExtractKeySamples(string text, int max)
        {
            var keys = new List<string>();
            var seen = new HashSet<string>();
            Action<string> add = k =>
            {
                k = UnescapeJson((k ?? "").Trim());
                if (k.Length == 0 || k.Length > 60 || seen.Contains(k)) return;
                seen.Add(k); if (keys.Count < max) keys.Add(k);
            };
            foreach (System.Text.RegularExpressions.Match m in
                System.Text.RegularExpressions.Regex.Matches(text, @"""(?<key>[^""\r\n]{1,60})""\s*:"))
                add(m.Groups["key"].Value);
            foreach (System.Text.RegularExpressions.Match m in
                System.Text.RegularExpressions.Regex.Matches(text, @"(?m)^[ \t]*(?<key>[A-Za-z0-9_\-\.一-鿿 ]{1,60}?)[ \t]*[:=]"))
                add(m.Groups["key"].Value);
            foreach (System.Text.RegularExpressions.Match m in
                System.Text.RegularExpressions.Regex.Matches(text, @"<(?<key>[A-Za-z0-9_\-\.一-鿿]{1,60})[ >]"))
                add(m.Groups["key"].Value);
            return keys;
        }
        // 一份配置能识别出几个设备字段（麦克风/扬声器/Messenger输入/Messenger输出），选文件打分用
        public static int DeviceFieldScore(string text)
        {
            var seen = new HashSet<SettingId>();
            foreach (KeyValueHit h in FindKeyValues(text))
                if (h.Id == SettingId.Mic || h.Id == SettingId.Speaker ||
                    h.Id == SettingId.MessengerInput || h.Id == SettingId.MessengerOutput)
                    seen.Add(h.Id);
            return seen.Count;
        }
        // 从逐项验证行里挑出没设对的设备字段名（✘ 开头的前四项）
        public static List<string> FailedDeviceItems(List<string> itemLines)
        {
            var failed = new List<string>();
            string[] labels = { "麦克风", "扬声器", "Messenger输入设备", "Messenger输出设备" };
            foreach (string label in labels)
            {
                bool ok = false;
                foreach (string line in itemLines)
                    if (line.StartsWith("✔ " + label)) { ok = true; break; }
                if (!ok) failed.Add(label);
            }
            return failed;
        }
        private static bool LooksLikeDeviceId(string v)
        {
            if (string.IsNullOrEmpty(v)) return false;
            string t = v.Trim();
            return t.StartsWith("{") || t.Contains("{0.0.") ||
                   System.Text.RegularExpressions.Regex.IsMatch(t, @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-");
        }
        private static bool IsNumericOrBool(string v)
        {
            if (string.IsNullOrEmpty(v)) return false;
            string t = v.Trim().ToLowerInvariant();
            double d;
            return t == "true" || t == "false" ||
                   double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        }
        public static string DesiredValue(SettingId id, DesiredSettings d)
        {
            switch (id)
            {
                case SettingId.Mic: return d.MicName;
                case SettingId.Speaker: return d.SpeakerName;
                case SettingId.MessengerInput: return d.Line1Name;
                case SettingId.MessengerOutput: return d.OutB2Name;
                case SettingId.Recognition: return "本地";
                case SettingId.TextTranslation: return "本地";
                default: return "微软";
            }
        }
        // 当前值是否已正确（按特征判断，不要求与期望字符串完全一致）
        public static bool IsValueCorrect(SettingId id, string current, DesiredSettings d)
        {
            if (string.IsNullOrEmpty(current)) return false;
            string v = current.Trim();
            string desired = DesiredValue(id, d);
            if (!string.IsNullOrEmpty(desired) &&
                string.Equals(v, desired, StringComparison.OrdinalIgnoreCase)) return true;
            switch (id)
            {
                case SettingId.Mic:
                    // 只认与期望麦克风一致；期望本身是阵列时才认阵列名，Voicemod 等虚拟麦永远算错
                    if (ContainsIgnoreCase(v, "voicemod") || ContainsIgnoreCase(v, "voicemeeter")) return false;
                    if (!string.IsNullOrEmpty(desired) &&
                        (desired.Contains("麦克风阵列") || ContainsIgnoreCase(desired, "microphone array")))
                        return v.Contains("麦克风阵列") || ContainsIgnoreCase(v, "microphone array");
                    if (string.IsNullOrEmpty(desired)) return false;
                    string ma = DeviceMatcher.CoreName(v), mb = DeviceMatcher.CoreName(desired);
                    return ma.Length >= 4 && mb.Length >= 4 && (ma.Contains(mb) || mb.Contains(ma));
                case SettingId.Speaker:
                    if (string.IsNullOrEmpty(desired)) return false;
                    string a = DeviceMatcher.CoreName(v), b = DeviceMatcher.CoreName(desired);
                    return a.Length >= 4 && b.Length >= 4 && (a.Contains(b) || b.Contains(a));
                case SettingId.MessengerInput:
                    return VirtualDevices.IsLine1(v) && !ContainsIgnoreCase(v, "voicemod");
                case SettingId.MessengerOutput:
                    return ContainsIgnoreCase(v, "out b2") && !ContainsIgnoreCase(v, "out b1");
                case SettingId.Recognition:
                case SettingId.TextTranslation:
                    return (v.Contains("本地") || ContainsIgnoreCase(v, "local")) &&
                           !v.Contains("在线") && !ContainsIgnoreCase(v, "online") && !ContainsIgnoreCase(v, "cloud");
                case SettingId.TtsType:
                    return v.Contains("微软") || ContainsIgnoreCase(v, "microsoft");
            }
            return false;
        }
        // 值是否属于「能明确识别、可以改」的范围；数字/布尔/设备ID 等识别不了的不瞎改
        public static bool CanSetValue(SettingId id, string current, DesiredSettings d)
        {
            string desired = DesiredValue(id, d);
            if (string.IsNullOrEmpty(desired)) return false;      // 如耳机未连接
            // 期望值本身 sanity：麦克风/扬声器不许是虚拟设备，Messenger 两项必须分别是 Line 1 / Out B2，
            // 检测环节万一给错期望值，宁可不写也不能把字段写串
            if (id == SettingId.Mic && DeviceMatcher.IsVirtual(desired)) return false;
            if (id == SettingId.Speaker && DeviceMatcher.IsVirtual(desired)) return false;
            if (id == SettingId.MessengerInput && !VirtualDevices.IsLine1(desired)) return false;
            if (id == SettingId.MessengerOutput && !ContainsIgnoreCase(desired, "out b2")) return false;
            if (LooksLikeDeviceId(current) || IsNumericOrBool(current)) return false;
            if (id == SettingId.Recognition || id == SettingId.TextTranslation)
            {
                string v = current ?? "";
                // v2.5 真机：文字翻译选 Google 是常见现状，必须能自动改回本地
                return v.Contains("本地") || v.Contains("在线") || v.Contains("云") ||
                       v.Contains("谷歌") || v.Contains("百度") || v.Contains("有道") ||
                       ContainsIgnoreCase(v, "local") || ContainsIgnoreCase(v, "online") ||
                       ContainsIgnoreCase(v, "cloud") || ContainsIgnoreCase(v, "api") ||
                       ContainsIgnoreCase(v, "google") || ContainsIgnoreCase(v, "deepl") ||
                       ContainsIgnoreCase(v, "bing") || ContainsIgnoreCase(v, "microsoft") ||
                       ContainsIgnoreCase(v, "azure") || ContainsIgnoreCase(v, "openai");
            }
            if (id == SettingId.TtsType)
            {
                string v = current ?? "";
                return v.Contains("微软") || v.Contains("本地") || v.Contains("谷歌") || v.Contains("百度") ||
                       v.Contains("有道") || ContainsIgnoreCase(v, "microsoft") ||
                       ContainsIgnoreCase(v, "google") || ContainsIgnoreCase(v, "edge") ||
                       ContainsIgnoreCase(v, "azure") || ContainsIgnoreCase(v, "local");
            }
            return true; // 设备项：键已明确识别，值是设备名就设对
        }
        // 按键值核对并修正一份配置文本；changes 记录改动，unrecognized 记录识别不了的项
        public static string ApplyDesiredSettings(string text, DesiredSettings d,
            List<string> changes, List<string> unrecognized)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var hits = FindKeyValues(text);
            // 从后往前替换，避免位置偏移
            for (int i = hits.Count - 1; i >= 0; i--)
            {
                KeyValueHit h = hits[i];
                if (IsValueCorrect(h.Id, h.Value, d)) continue;
                if (!CanSetValue(h.Id, h.Value, d))
                {
                    unrecognized.Add(SettingLabel(h.Id) + "（当前值「" + h.Value + "」识别不了，未改）");
                    continue;
                }
                string desired = DesiredValue(h.Id, d);
                text = text.Substring(0, h.ValueStart) + desired +
                       text.Substring(h.ValueStart + h.ValueLength);
                changes.Add(SettingLabel(h.Id) + "：" + h.Value + " → " + desired);
            }
            // 键识别不出来就不写：禁止全文盲目字符串替换，那正是字段串位的来源。
            // 没定位到的字段由 VerifySettings 逐项报明，用户按清单手动设。
            return text;
        }
        // 非设备项没设对时说人话：现在是什么、有什么影响、手动改哪项（v2.5）
        public static string NonDeviceHint(SettingId id, string current)
        {
            string v = current ?? "";
            if (id == SettingId.TextTranslation &&
                (ContainsIgnoreCase(v, "google") || v.Contains("谷歌")))
                return "现在是 Google，联网翻译、文字会发到 Google；点一键配置可自动改「本地」，改不动请在 SpeechTranslate 设置里手动把文字翻译改「本地」";
            if (id == SettingId.Recognition)
                return "现在是「" + v + "」，建议改「本地」：识别在本机跑、不联网；点一键配置可自动改，改不动请在 SpeechTranslate 设置里手动把语音识别改「本地」";
            if (id == SettingId.TextTranslation)
                return "现在是「" + v + "」，建议改「本地」：翻译在本机跑、不联网；点一键配置可自动改，改不动请在 SpeechTranslate 设置里手动把文字翻译改「本地」";
            return "现在是「" + v + "」，建议改「微软」；点一键配置可自动改，改不动请在 SpeechTranslate 设置里手动把 TTS类型改「微软」";
        }
        // 只读核对当前 SpeechTranslate 配置（自检用，不写文件、不要求关闭软件）：
        // 选文件仍靠强证据，证据不足明确报没确认，绝不拿别的文件冒充。
        public static List<string> VerifyCurrent(DesiredSettings desired, string learnedPath)
        {
            var lines = new List<string>();
            try
            {
                var dirs = CandidateDirs(FindExePath());
                var candidates = ScanCandidateFiles(dirs);
                if (!string.IsNullOrEmpty(learnedPath) && File.Exists(learnedPath) &&
                    !candidates.Contains(learnedPath))
                    candidates.Insert(0, learnedPath);
                var evidences = new List<CandidateEvidence>();
                foreach (string file in candidates)
                {
                    try
                    {
                        Encoding enc; bool bom;
                        string text = ReadTextPreservingEncoding(file, out enc, out bom);
                        if (!LooksLikeText(text)) continue;
                        bool learned = !string.IsNullOrEmpty(learnedPath) &&
                            string.Equals(file, learnedPath, StringComparison.OrdinalIgnoreCase);
                        evidences.Add(EvaluateCandidate(file, text, desired, learned));
                    }
                    catch { }
                }
                string reason;
                CandidateEvidence best = ChooseBestCandidate(evidences, out reason);
                if (best == null)
                {
                    lines.Add("✘ SpeechTranslate 配置：没锁定真实配置文件（" + reason +
                              "），点「学习翻译软件配置位置」锁定后再一键配置");
                    return lines;
                }
                Encoding enc2; bool bom2;
                string after = ReadTextPreservingEncoding(best.Path, out enc2, out bom2);
                lines.AddRange(VerifySettings(after, desired));
            }
            catch (Exception ex)
            {
                Log.Write("自检核对 SpeechTranslate 配置失败: " + ex.Message);
                lines.Add("✘ SpeechTranslate 配置：核对失败，点「一键配置」重试或导出诊断包");
            }
            return lines;
        }

        // 读回验证：对一份配置文本按字段逐项判定，返回每项状态行。
        // 字段键没识别出来就明确报没设对，绝不拿全文特征词冒充该字段已正确
        // （v1.4 真机 bug：文件里别处有 Out B2 字样时，Messenger输出=B1 也被打勾）。
        public static List<string> VerifySettings(string text, DesiredSettings d)
        {
            var lines = new List<string>();
            var hits = FindKeyValues(text);
            foreach (SettingId id in Enum.GetValues(typeof(SettingId)))
            {
                var mine = new List<KeyValueHit>();
                foreach (KeyValueHit h in hits) if (h.Id == id) mine.Add(h);
                string label = SettingLabel(id);
                bool isDevice = id == SettingId.Mic || id == SettingId.Speaker ||
                                id == SettingId.MessengerInput || id == SettingId.MessengerOutput;
                if (mine.Count == 0)
                {
                    lines.Add(isDevice
                        ? "✘ " + label + "：没设好，请手动核对"
                        : "⚠ " + label + "：没自动确认，请在翻译软件里看一眼是「" +
                          DesiredValue(id, d) + "」就行");
                    continue;
                }
                KeyValueHit bad = null;
                foreach (KeyValueHit h in mine)
                    if (!IsValueCorrect(id, h.Value, d)) { bad = h; break; }
                if (bad == null)
                    lines.Add("✔ " + label + " 已设好");
                else if (string.IsNullOrEmpty(DesiredValue(id, d)))
                    lines.Add("✘ " + label + "：耳机未连接，请先连上耳机再点一键配置");
                else if (!isDevice)
                    lines.Add("⚠ " + label + "：" + NonDeviceHint(id, bad.Value));
                else
                    lines.Add("✘ " + label + "：现在是「" + bad.Value + "」，没设好，请手动核对");
            }
            return lines;
        }

        // 麦克风的 Windows 显示名（从本机捕获端点检测匹配）
        public static string WindowsDisplayNameForMic(string voicemeeterName)
        {
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(CoreAudio.ECapture))
            {
                if (DeviceMatcher.IsVirtual(e.FriendlyName)) continue;
                if (!string.IsNullOrEmpty(voicemeeterName))
                {
                    string a = DeviceMatcher.CoreName(voicemeeterName);
                    string b = DeviceMatcher.CoreName(e.FriendlyName);
                    if (a == b || (a.Length >= 4 && b.Contains(a)) || (b.Length >= 4 && a.Contains(b)))
                        return e.FriendlyName;
                }
                else if (DeviceMatcher.NameContains(e.FriendlyName, "麦克风阵列") ||
                         DeviceMatcher.NameContains(e.FriendlyName, "microphone array"))
                    return e.FriendlyName;
            }
            return voicemeeterName ?? "";
        }
        // Voicemeeter Out B2 的 Windows 显示名（从本机捕获端点检测）
        public static string OutB2DisplayName()
        {
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(CoreAudio.ECapture))
                if (VirtualDevices.IsOutB2(e.FriendlyName)) return e.FriendlyName;
            return "Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)";
        }
        // 耳机的 Windows 显示名（SpeechTranslate 下拉里看到的名字），从 CoreAudio 端点里找真实名
        public static string WindowsDisplayNameForSpeaker(string voicemeeterName)
        {
            if (string.IsNullOrEmpty(voicemeeterName)) return voicemeeterName;
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(CoreAudio.ERender))
            {
                if (DeviceMatcher.IsVirtual(e.FriendlyName)) continue;
                string a = DeviceMatcher.CoreName(voicemeeterName);
                string b = DeviceMatcher.CoreName(e.FriendlyName);
                if (a == b || (a.Length >= 4 && b.Contains(a)) || (b.Length >= 4 && a.Contains(b)))
                    return e.FriendlyName;
            }
            return voicemeeterName;
        }
        // Line 1 的 Windows 显示名，如「线路 (Virtual Audio Cable)」
        public static string Line1DisplayName()
        {
            var render = new List<string>(); var capture = new List<string>();
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(CoreAudio.ERender)) render.Add(e.FriendlyName);
            foreach (CoreAudio.Endpoint e in CoreAudio.ListEndpoints(CoreAudio.ECapture)) capture.Add(e.FriendlyName);
            string name = VirtualDevices.ChooseRenderName(render, capture);
            return name != "" ? name : "CABLE Input (VB-Audio Virtual Cable)";
        }
    }

    // ---- v2.6 自动更新：GitHub 清单检查 + SHA256 校验 + 备份替换失败回滚 ----
    public static class AutoUpdater
    {
        public const string CurrentVersion = "2.7.0";
        public const string DisplayVersion = "v2.7";
        public const string ManifestUrl =
            "https://raw.githubusercontent.com/yixiulab/VoiceModeSwitcher/main/version.json";
        public const string DefaultDownloadUrl =
            "https://github.com/yixiulab/VoiceModeSwitcher/raw/main/VoiceModeSwitcher.exe";

        public class Manifest
        {
            public string Version = "";
            public string DownloadUrl = "";
            public string Sha256 = "";
            public string Notes = "";
        }

        // 版本比较：a>b 返回正数，相等 0，a<b 负数；段数不同补 0，非法段按 0
        public static int CompareVersions(string a, string b)
        {
            int[] pa = ParseVersion(a), pb = ParseVersion(b);
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                int va = i < pa.Length ? pa[i] : 0;
                int vb = i < pb.Length ? pb[i] : 0;
                if (va != vb) return va.CompareTo(vb);
            }
            return 0;
        }
        private static int[] ParseVersion(string v)
        {
            if (string.IsNullOrEmpty(v)) return new int[0];
            v = v.Trim().TrimStart('v', 'V');
            string[] parts = v.Split('.');
            var list = new List<int>();
            foreach (string p in parts)
            {
                int n; int.TryParse(p.Trim(), out n);
                list.Add(n);
            }
            return list.ToArray();
        }
        public static bool IsNewer(string manifestVersion, string currentVersion)
        {
            return !string.IsNullOrEmpty(manifestVersion) &&
                   CompareVersions(manifestVersion, currentVersion) > 0;
        }

        // 清单解析（零依赖正则取字段）；缺版本或缺哈希返回 null，绝不拿残缺清单更新
        public static Manifest ParseManifest(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            var m = new Manifest
            {
                Version = JsonField(json, "version"),
                DownloadUrl = JsonField(json, "download_url"),
                Sha256 = JsonField(json, "sha256"),
                Notes = JsonField(json, "notes")
            };
            if (string.IsNullOrEmpty(m.DownloadUrl)) m.DownloadUrl = JsonField(json, "url");
            if (string.IsNullOrEmpty(m.Version) || string.IsNullOrEmpty(m.Sha256)) return null;
            if (m.Sha256.Length != 64) return null;
            foreach (char c in m.Sha256)
                if (!Uri.IsHexDigit(c)) return null;
            if (string.IsNullOrEmpty(m.DownloadUrl)) m.DownloadUrl = DefaultDownloadUrl;
            if (!IsTrustedDownloadUrl(m.DownloadUrl)) return null;
            return m;
        }
        private static string JsonField(string json, string key)
        {
            var match = System.Text.RegularExpressions.Regex.Match(json,
                "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
            return match.Success ? match.Groups[1].Value.Trim() : "";
        }
        // 只认本仓库的 GitHub 地址，清单被篡改指向别处一律拒绝
        public static bool IsTrustedDownloadUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            if (uri.Scheme != "https") return false;
            string host = uri.Host.ToLowerInvariant();
            if (host != "github.com" && host != "raw.githubusercontent.com") return false;
            return uri.AbsolutePath.IndexOf("/yixiulab/VoiceModeSwitcher/",
                StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string Sha256OfFile(string path)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                byte[] h = sha.ComputeHash(fs);
                var sb = new StringBuilder();
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
        public static bool VerifyHash(string path, string expectedSha256)
        {
            try
            {
                if (!File.Exists(path) || string.IsNullOrEmpty(expectedSha256)) return false;
                return string.Equals(Sha256OfFile(path), expectedSha256.Trim(),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // 替换决策：新文件就位且非空才算成功，否则回滚旧版
        public static bool ShouldRollback(bool copySucceeded, long newFileSize)
        {
            return !copySucceeded || newFileSize <= 0;
        }

        // 每天检查一次：从未查过或距上次满 24 小时才查
        public static bool CheckDue(DateTime lastCheckUtc, DateTime nowUtc)
        {
            if (lastCheckUtc == DateTime.MinValue) return true;
            return (nowUtc - lastCheckUtc).TotalHours >= 24;
        }

        // 生成替换脚本：等旧进程退出 -> 备份旧 exe -> 复制新版 -> 失败回滚 -> 重启软件
        public static string BuildUpdateScript(int pid, string currentExe, string newExe,
            string backupExe, string restartArgs)
        {
            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 65001 >nul");
            sb.AppendLine(":waitloop");
            sb.AppendLine("tasklist /FI \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul");
            sb.AppendLine("if not errorlevel 1 (timeout /t 1 /nobreak >nul & goto waitloop)");
            sb.AppendLine("copy /y \"" + currentExe + "\" \"" + backupExe + "\" >nul");
            sb.AppendLine("copy /y \"" + newExe + "\" \"" + currentExe + "\" >nul");
            sb.AppendLine("if errorlevel 1 goto rollback");
            sb.AppendLine("for %%A in (\"" + currentExe + "\") do if %%~zA==0 goto rollback");
            sb.AppendLine("goto launch");
            sb.AppendLine(":rollback");
            sb.AppendLine("copy /y \"" + backupExe + "\" \"" + currentExe + "\" >nul");
            sb.AppendLine(":launch");
            sb.AppendLine("start \"\" \"" + currentExe + "\" " + restartArgs);
            sb.AppendLine("del \"" + newExe + "\" >nul 2>nul");
            sb.AppendLine("del \"%~f0\" >nul 2>nul");
            return sb.ToString();
        }

        public class CheckResult
        {
            public bool HasUpdate;
            public Manifest Manifest;
            public string Message = "";
            public bool NetworkFailed;
        }

        // 拉清单判断有没有新版；无网络静默（NetworkFailed=true，调用方自动检查时不打扰）
        public static CheckResult CheckForUpdate()
        {
            var r = new CheckResult();
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string json;
                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "VoiceModeSwitcher/" + CurrentVersion);
                    client.Headers.Add("Cache-Control", "no-cache");
                    json = client.DownloadString(ManifestUrl);
                }
                r.Manifest = ParseManifest(json);
                if (r.Manifest == null)
                {
                    r.Message = "更新清单读不懂，先不更新。";
                    Log.Write("自动更新：清单解析失败");
                    return r;
                }
                r.HasUpdate = IsNewer(r.Manifest.Version, CurrentVersion);
                r.Message = r.HasUpdate
                    ? "发现新版 v" + r.Manifest.Version + "，正在下载更新…"
                    : "已经是最新版 " + DisplayVersion + "。";
                Log.Write("自动更新检查：清单版本=" + r.Manifest.Version + " 当前=" + CurrentVersion +
                          " 有新版=" + r.HasUpdate);
                return r;
            }
            catch (Exception ex)
            {
                r.NetworkFailed = true;
                r.Message = "检查更新失败（网络问题），先不更新。";
                Log.Write("自动更新检查失败: " + ex.Message);
                return r;
            }
        }

        // 下载新版到临时文件并校验哈希；校验不过删掉文件、返回 null
        public static string DownloadAndVerify(Manifest m, out string message)
        {
            message = "";
            try
            {
                string dir = Path.Combine(AppConfig.ConfigDir, "update");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "VoiceModeSwitcher-" + m.Version + ".exe");
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "VoiceModeSwitcher/" + CurrentVersion);
                    client.DownloadFile(m.DownloadUrl, path);
                }
                if (!VerifyHash(path, m.Sha256))
                {
                    Log.Write("自动更新：下载文件哈希校验失败，已删除不安装");
                    try { File.Delete(path); } catch { }
                    message = "新版下载好了但校验没通过，为安全不安装。请稍后再试。";
                    return null;
                }
                Log.Write("自动更新：新版下载并校验通过 " + path);
                return path;
            }
            catch (Exception ex)
            {
                Log.Write("自动更新下载失败: " + ex.Message);
                message = "新版下载失败（网络问题），先不更新。";
                return null;
            }
        }

        // 目录可写才替换（装在 Program Files 又没权限时别退出软件，提示手动更新）
        public static bool DirectoryWritable(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".vms-update-probe-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        // 写替换脚本并启动；成功后调用方保存配置并退出，脚本完成替换+重启
        public static bool LaunchUpdater(string newExePath, string restartArgs, out string message)
        {
            message = "";
            try
            {
                string currentExe = Application.ExecutablePath;
                string dir = Path.GetDirectoryName(currentExe);
                if (!DirectoryWritable(dir))
                {
                    message = "软件所在文件夹没写权限，自动更新不了。请手动下载新版覆盖，或把软件移到桌面/文档文件夹。";
                    Log.Write("自动更新：目录不可写 " + dir);
                    return false;
                }
                string backupExe = currentExe + ".bak";
                string scriptPath = Path.Combine(AppConfig.ConfigDir, "update", "apply-update.bat");
                Directory.CreateDirectory(Path.GetDirectoryName(scriptPath));
                File.WriteAllText(scriptPath,
                    BuildUpdateScript(Process.GetCurrentProcess().Id, currentExe, newExePath,
                        backupExe, restartArgs),
                    new UTF8Encoding(false));
                var psi = new ProcessStartInfo("cmd.exe", "/c \"" + scriptPath + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi);
                Log.Write("自动更新：替换脚本已启动，软件即将退出重启");
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("自动更新启动替换失败: " + ex.Message);
                message = "自动更新启动失败，先继续用当前版。";
                return false;
            }
        }
    }

    public static class SelfTest
    {
        private static int failures;
        private static void Check(bool cond, string name)
        {
            Console.WriteLine((cond ? "PASS " : "FAIL ") + name);
            Log.Write("SELFTEST " + (cond ? "PASS " : "FAIL ") + name);
            if (!cond) failures++;
        }
        private static float P(Dictionary<string, float> p, string key)
        {
            float v; return p.TryGetValue(key, out v) ? v : -999;
        }
        public static int Run()
        {
            failures = 0;
            var c = new Controls { MyOn = true, MyGain = 0, WebOn = false, WebGain = -8, OtherOn = true, OtherGain = 0, MonitorEnglish = true };

            var t = ModeLogic.BuildParameters(VoiceMode.Translate, c);
            Check(P(t, "Strip[0].Mute") == 1 && P(t, "Strip[0].B1") == 0, "翻译模式中文不进B1");
            Check(P(t, "Strip[1].Mute") == 1, "翻译模式变声麦静音");
            Check(P(t, "Strip[2].Mute") == 0 && P(t, "Strip[2].B1") == 1 && P(t, "Strip[2].A1") == 1, "翻译模式英语进B1+监听");
            Check(P(t, "Strip[3].A1") == 1 && P(t, "Strip[3].B1") == 0, "翻译模式网页默认不给对方");
            Check(P(t, "Strip[4].B2") == 1 && P(t, "Strip[4].A1") == 0 && P(t, "Strip[4].B1") == 0, "翻译模式对方进B2");
            c.WebOn = true;
            t = ModeLogic.BuildParameters(VoiceMode.Translate, c);
            Check(P(t, "Strip[3].B1") == 1, "翻译模式网页开关开B1");
            c.WebOn = false; c.MyOn = false;
            t = ModeLogic.BuildParameters(VoiceMode.Translate, c);
            Check(P(t, "Strip[2].Mute") == 1, "翻译模式我的声音关=英语静音");
            c.MyOn = true;

            var n = ModeLogic.BuildParameters(VoiceMode.Normal, c);
            Check(P(n, "Strip[0].Mute") == 0 && P(n, "Strip[0].B1") == 1 && P(n, "Strip[0].A1") == 0, "正常模式原声进B1");
            Check(P(n, "Strip[2].Mute") == 1 && P(n, "Strip[2].B1") == 0, "正常模式英语路静音");
            Check(P(n, "Strip[3].A1") == 1 && P(n, "Strip[3].B1") == 0, "正常模式网页只给自己");
            Check(P(n, "Strip[4].A1") == 1 && P(n, "Strip[4].B2") == 0, "正常模式对方进耳机不进B2");

            c.WebOn = true;
            var s = ModeLogic.BuildParameters(VoiceMode.Share, c);
            Check(P(s, "Strip[0].B1") == 1 && P(s, "Strip[3].A1") == 1 && P(s, "Strip[3].B1") == 1, "共享模式原声+网页给对方");
            Check(P(s, "Strip[2].Mute") == 1 && P(s, "Strip[4].A1") == 1 && P(s, "Strip[4].B2") == 0, "共享模式英语静音对方进耳机");
            c.MyOn = false;
            s = ModeLogic.BuildParameters(VoiceMode.Share, c);
            Check(P(s, "Strip[0].Mute") == 1 && P(s, "Strip[3].B1") == 1, "共享模式关麦网页照常");
            c.MyOn = true; c.WebOn = false;
            s = ModeLogic.BuildParameters(VoiceMode.Share, c);
            Check(P(s, "Strip[3].B1") == 0 && P(s, "Strip[0].Mute") == 0, "共享模式关网页麦照常");
            c.OtherOn = false;
            s = ModeLogic.BuildParameters(VoiceMode.Share, c);
            Check(P(s, "Strip[4].Mute") == 1, "对方声音开关绑Strip4.Mute");
            c.OtherOn = true;
            for (int b = 0; b < 5; b++)
                Check(P(s, "Bus[" + b + "].Mute") == 0 && P(s, "Bus[" + b + "].Gain") == 0, "总线" + b + "不静音增益0");
            for (int i = 0; i < 5; i++)
                Check(P(s, "Strip[" + i + "].A2") == 0 && P(s, "Strip[" + i + "].A3") == 0 && P(s, "Strip[" + i + "].Solo") == 0, "Strip" + i + " A2/A3/Solo关");

            // mock 应用+读回
            var mock = new MockVoicemeeterClient();
            var failed = ModeApplier.Apply(mock, VoiceMode.Translate, new Controls());
            Check(failed.Count == 0, "mock应用翻译模式读回一致");
            Check(DeviceMatcher.FindByKeyword(mock.InputDevices(), "Line 1", 3) != null, "mock设备含Line1");

            // 设备分类/匹配
            Check(DeviceMatcher.IsVirtual("Voicemeeter Input (VB-Audio Voicemeeter VAIO)"), "虚拟设备识别Voicemeeter");
            Check(DeviceMatcher.IsVirtual("Line 1 (Virtual Audio Cable)"), "虚拟设备识别Line1");
            Check(!DeviceMatcher.IsVirtual("耳机 (USB Audio)"), "真实耳机不误判");
            var devs = new List<DeviceInfo>
            {
                new DeviceInfo { Name = "耳机 (2- USB Audio)", HardwareId = "HID-HP", Type = 3 },
                new DeviceInfo { Name = "耳机 (USB Audio)", HardwareId = "HID-OTHER", Type = 1 },
            };
            Check(DeviceMatcher.Match(devs, "耳机 (USB Audio)", "HID-HP").HardwareId == "HID-HP", "HardwareId优先匹配");
            Check(DeviceMatcher.Match(devs, "耳机 (USB Audio)", "").Name.Contains("2-"), "名称模糊匹配序号变化");
            Check(DeviceMatcher.Match(devs, "不存在的设备", "HID-NONE") == null, "匹配不到返回null");
            var real = DeviceMatcher.RealCandidates(mock.OutputDevices());
            Check(real.Count == 1 && real[0].Name.Contains("耳机"), "真实候选过滤虚拟设备");

            // 配置存取
            string tmp = Path.Combine(Path.GetTempPath(), "vms-selftest-" + Guid.NewGuid().ToString("N") + ".ini");
            var cfg = new AppConfig { MicName = "麦克风阵列", MicHardwareId = "H1", SpeakerName = "耳机", Mode = VoiceMode.Share, TranslatorExe = "translator.exe", WizardDone = true };
            cfg.WebOnByMode[2] = true; cfg.MyGain = -3;
            cfg.SaveTo(tmp);
            var loaded = AppConfig.LoadFrom(tmp);
            Check(loaded.MicName == "麦克风阵列" && loaded.Mode == VoiceMode.Normal && loaded.WebOnByMode[1] && loaded.MyGain == -3 && loaded.WizardDone, "配置存取一致");
            try { File.Delete(tmp); } catch { }

            Check(CoreAudio.IsProtectedProcess("voicemeeterpro.exe"), "不误静音Voicemeeter");
            Check(!CoreAudio.IsProtectedProcess("SpeechTranslate.exe"), "SpeechTranslate可静音");

            // 虚拟设备名变体匹配（用户真机误报回归）
            var vIn = new List<DeviceInfo>
            {
                new DeviceInfo { Name = "麦克风", HardwareId = "H1", Type = 3, IsInput = true },
                new DeviceInfo { Name = "Line 1 (Virtual Audio Cable)", HardwareId = "H2", Type = 3, IsInput = true },
                new DeviceInfo { Name = "Voicemeeter VAIO", HardwareId = "H3", Type = 3, IsInput = true },
                new DeviceInfo { Name = "Voicemeeter AUX VAIO", HardwareId = "H4", Type = 3, IsInput = true },
            };
            var vOut = new List<DeviceInfo>
            {
                new DeviceInfo { Name = "CQ27G2S (NVIDIA High Definition Audio)", HardwareId = "H5", Type = 3 },
                new DeviceInfo { Name = "Voicemeeter VAIO", HardwareId = "H6", Type = 3 },
                new DeviceInfo { Name = "Voicemeeter AUX VAIO", HardwareId = "H7", Type = 3 },
                new DeviceInfo { Name = "Line 1 (Virtual Audio Cable)", HardwareId = "H8", Type = 3 },
            };
            var vc = VirtualDevices.Check(vIn, vOut);
            Check(vc.AllOk, "虚拟设备VAIO变体名全识别不误报");
            var vIn2 = new List<DeviceInfo>
            {
                new DeviceInfo { Name = "Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)", Type = 3, IsInput = true },
                new DeviceInfo { Name = "Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)", Type = 3, IsInput = true },
                new DeviceInfo { Name = "Line 1 (Virtual Audio Cable)", Type = 3, IsInput = true },
            };
            var vOut2 = new List<DeviceInfo>
            {
                new DeviceInfo { Name = "Voicemeeter Input (VB-Audio Voicemeeter VAIO)", Type = 3 },
                new DeviceInfo { Name = "Voicemeeter AUX Input (VB-Audio Voicemeeter VAIO)", Type = 3 },
            };
            Check(VirtualDevices.Check(vIn2, vOut2).AllOk, "虚拟设备Windows显示名全识别");
            var vcMiss = VirtualDevices.Check(new List<DeviceInfo>(), vOut2);
            Check(!vcMiss.AllOk && vcMiss.Missing.Contains("Line 1") && vcMiss.Missing.Contains("Voicemeeter Out B2"), "缺哪项具体报哪项");
            Check(VirtualDevices.FindLine1(vIn) != null, "FindLine1变体");
            // v2.4 双虚拟线并存：Messenger输入与 Strip2 必须同一套，优先 VB-CABLE
            var dualCapture = new List<DeviceInfo>
            {
                new DeviceInfo { Name = "Line 1 (Virtual Audio Cable)", Type = 3, IsInput = true },
                new DeviceInfo { Name = "CABLE Output (VB-Audio Virtual Cable)", Type = 3, IsInput = true },
            };
            var dualRender = new List<string> { "Line 1 (Virtual Audio Cable)", "CABLE Input (VB-Audio Virtual Cable)",
                "Voicemeeter Input (VB-Audio Voicemeeter VAIO)" };
            var dualPair = VirtualDevices.ChoosePair(dualCapture, dualRender);
            Check(dualPair.Complete && dualPair.Kind == VirtualDevices.CableKind.Vac &&
                  dualPair.RenderName.Contains("Line 1") && dualPair.Capture.Name.Contains("Line 1"),
                  "双虚拟线并存优先Line1成对(SpeechTranslate能选的)");
            Check(VirtualDevices.PairConsistent(dualPair.RenderName, dualPair.Capture.Name), "双虚拟线两头配对一致");
            Check(!VirtualDevices.PairConsistent("Line 1 (Virtual Audio Cable)", "CABLE Output (VB-Audio Virtual Cable)"),
                  "Line1配CABLE Output判不一致(v2.4真机bug)");
            var vacPair = VirtualDevices.ChoosePair(
                new List<DeviceInfo> { new DeviceInfo { Name = "Line 1 (Virtual Audio Cable)", Type = 3, IsInput = true } },
                new List<string> { "线路 (Virtual Audio Cable)" });
            Check(vacPair.Complete && vacPair.Kind == VirtualDevices.CableKind.Vac, "只有VAC时Line1两头成对");
            var halfPair = VirtualDevices.ChoosePair(dualCapture,
                new List<string> { "Line 1 (Virtual Audio Cable)" });
            Check(halfPair.Complete && halfPair.Kind == VirtualDevices.CableKind.Vac,
                  "只有Line1播放端时Line1两头配对");
            var vbOnlyPair = VirtualDevices.ChoosePair(
                new List<DeviceInfo> { new DeviceInfo { Name = "CABLE Output (VB-Audio Virtual Cable)", Type = 3, IsInput = true } },
                new List<string> { "CABLE Input (VB-Audio Virtual Cable)" });
            Check(vbOnlyPair.Complete && vbOnlyPair.Kind == VirtualDevices.CableKind.VbCable,
                  "没有VAC时退VB-CABLE成对");
            Check(VirtualDevices.ChooseRenderName(dualRender,
                new List<string> { "Line 1 (Virtual Audio Cable)", "CABLE Output (VB-Audio Virtual Cable)" })
                  .Contains("Line 1"), "Messenger输入选名与Strip2同优先序");
            // v1.4：虚拟设备查 Windows CoreAudio 端点名单（播放+录音），不查硬件名单
            var epCapture = new List<string> { "麦克风阵列 (Intel)", "Line 1 (Virtual Audio Cable)",
                "Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)", "Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)" };
            var epRender = new List<string> { "Speaker (Realtek(R) Audio)", "Line 1 (Virtual Audio Cable)",
                "Voicemeeter Input (VB-Audio Voicemeeter VAIO)", "Voicemeeter AUX Input (VB-Audio Voicemeeter VAIO)" };
            Check(VirtualDevices.CheckEndpoints(epCapture, epRender).AllOk, "虚拟设备从端点名单全识别");
            var hwOnly = VirtualDevices.CheckEndpoints(
                new List<string> { "麦克风阵列 (Intel)", "Line 1 (Virtual Audio Cable)" },
                new List<string> { "Speaker (Realtek(R) Audio)" });
            Check(!hwOnly.AllOk && hwOnly.Missing.Count == 4, "硬件名单查虚拟端点必然缺四项(v1.3误报复现)");
            // 读回宽字符解码：中文标签/设备名不乱码
            var wideBuf = new byte[512 * 2];
            byte[] labelBytes = Encoding.Unicode.GetBytes("中文麦克风");
            Array.Copy(labelBytes, wideBuf, labelBytes.Length);
            Check(VoicemeeterClient.DecodeWideBuffer(wideBuf) == "中文麦克风", "读回UTF16中文标签解码不乱码");
            // mock 模拟官方语义：Device.wdm 只写、Device.name 只读
            var mockVm = new MockVoicemeeterClient();
            mockVm.SetString("Strip[0].Device.wdm", "麦克风阵列 (Intel)");
            mockVm.SetString("Strip[0].Label", "中文麦克风");
            string readBack;
            Check(mockVm.GetString("Strip[0].Device.name", out readBack) && readBack == "麦克风阵列 (Intel)",
                "设备读回走Device.name");
            Check(!mockVm.GetString("Strip[0].Device.wdm", out readBack), "Device.wdm只写读回为空");
            Check(mockVm.GetString("Strip[0].Label", out readBack) && readBack == "中文麦克风", "标签读回中文一致");

            // SpeechTranslate 进程名匹配
            Check(TranslatorProcess.IsMatch("SpeechTranslate"), "SpeechTranslate无后缀匹配");
            Check(TranslatorProcess.IsMatch("speechtranslate.exe"), "speechtranslate小写匹配");
            Check(TranslatorProcess.IsMatch("SpeechTranslate_v2.exe"), "SpeechTranslate变体匹配");
            Check(!TranslatorProcess.IsMatch("voicemeeter.exe"), "非翻译进程不匹配");
            Check(!TranslatorProcess.IsMatch(""), "空进程名不匹配");

            // 一键配置自动选设备：避开显示器音箱、优先耳机与麦克风阵列
            var spkCands = new List<DeviceInfo>
            {
                new DeviceInfo { Name = "CQ27G2S (NVIDIA High Definition Audio)", HardwareId = "S1", Type = 3 },
                new DeviceInfo { Name = "扬声器 (Realtek Audio)", HardwareId = "S2", Type = 3 },
                new DeviceInfo { Name = "耳机 (EDIFIER X5 Pro)", HardwareId = "S3", Type = 3 },
                new DeviceInfo { Name = "Voicemeeter Input (VB-Audio Voicemeeter VAIO)", HardwareId = "S4", Type = 3 },
            };
            Check(DeviceMatcher.AutoSelectSpeaker(spkCands, "CQ27G2S (NVIDIA High Definition Audio)").Name.Contains("EDIFIER"), "自动选耳机避开显示器音箱");
            var spkOnlyDisplay = new List<DeviceInfo> { spkCands[0] };
            Check(DeviceMatcher.IsDisplaySpeaker(DeviceMatcher.AutoSelectSpeaker(spkOnlyDisplay, "").Name), "只有显示器音箱时选它并可警告");
            var micCands = new List<DeviceInfo>
            {
                new DeviceInfo { Name = "麦克风 (Realtek Audio)", HardwareId = "M1", Type = 3, IsInput = true },
                new DeviceInfo { Name = "麦克风阵列 (Intel Smart Sound)", HardwareId = "M2", Type = 3, IsInput = true },
                new DeviceInfo { Name = "Line 1 (Virtual Audio Cable)", HardwareId = "M3", Type = 3, IsInput = true },
            };
            Check(DeviceMatcher.AutoSelectMic(micCands, "").Name.Contains("麦克风阵列"), "自动选麦克风阵列");
            Check(DeviceMatcher.AutoSelectMic(micCands, "麦克风 (Realtek Audio)").Name.Contains("Realtek"), "自动选麦优先系统默认");
            // 同 HardwareId 的截断名与完整名合并，保留完整名
            var dupMics = new List<DeviceInfo>
            {
                new DeviceInfo { Name = "麦克风", HardwareId = "MD", Type = 1, IsInput = true },
                new DeviceInfo { Name = "麦克风阵列 (Intel Smart Sound)", HardwareId = "MD", Type = 3, IsInput = true },
            };
            var dedup = DeviceMatcher.RealCandidates(dupMics);
            Check(dedup.Count == 1 && dedup[0].Name.Contains("阵列"), "截断设备名按HardwareId合并保留完整名");


            // 自动设置 SpeechTranslate：键值感知逐字段改（用户截图的错误组合回归）
            string headphone = "耳机 (EDIFIER X5 Pro)";
            string line1Name = "线路 (Virtual Audio Cable)";
            var stDesired = new SpeechTranslateConfig.DesiredSettings
            {
                MicName = "麦克风阵列 (适用于数字麦克风的英特尔® 智音技术)",
                SpeakerName = headphone,
                Line1Name = line1Name,
                OutB2Name = "Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)"
            };
            var stChanges = new List<string>(); var stUnrec = new List<string>();
            string stJson = "{\"mic\":\"麦克风阵列 (适用于数字麦克风的英特尔® 智音技术)\"," +
                "\"speaker\":\"CQ27G2S (NVIDIA High Definition Audio)\"," +
                "\"messengerInput\":\"线路 (Voicemod Virtual Audio Device (WDM))\"," +
                "\"messengerOutput\":\"Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)\",\"speed\":\"正常\"}";
            string stFixed = SpeechTranslateConfig.ApplyDesiredSettings(stJson, stDesired, stChanges, stUnrec);
            Check(stChanges.Count == 3, "翻译配置三处错误值全改对");
            Check(stFixed.Contains("\"mic\":\"麦克风阵列 (适用于数字麦克风的英特尔® 智音技术)\""),
                "回归:麦克风保持阵列不许变成Voicemod");
            Check(stFixed.Contains("\"speaker\":\"耳机 (EDIFIER X5 Pro)\""), "扬声器显示器音箱换耳机");
            Check(stFixed.Contains("\"messengerInput\":\"线路 (Virtual Audio Cable)\""), "Messenger输入Voicemod换Line1");
            Check(stFixed.Contains("\"messengerOutput\":\"Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)\""),
                "回归:Messenger输出B1换B2");
            Check(stFixed.Contains("\"speed\":\"正常\""), "其他内容不动");
            Check(!stFixed.Contains("Voicemod") && !stFixed.Contains("CQ27G2S") && !stFixed.Contains("Out B1"),
                "错误设备名无残留");
            Check(SpeechTranslateConfig.FailedDeviceItems(
                    SpeechTranslateConfig.VerifySettings(stFixed, stDesired)).Count == 0,
                "回归:改后四项读回全对");
            // 麦克风初始就是 Voicemod 麦（v1.4 串位后的状态）也能改回阵列
            var vmChanges = new List<string>(); var vmUnrec = new List<string>();
            string vmFixed = SpeechTranslateConfig.ApplyDesiredSettings(
                "{\"mic\":\"麦克风 (Voicemod Virtual Audio Device (WDM))\",\"speaker\":\"Speaker (Realtek(R) Audio)\"," +
                "\"messengerInput\":\"Line 1 (Virtual Audio Cable)\"," +
                "\"messengerOutput\":\"Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)\"}",
                stDesired, vmChanges, vmUnrec);
            Check(vmFixed.Contains("\"mic\":\"麦克风阵列") && !vmFixed.Contains("Voicemod") &&
                  vmFixed.Contains("\"messengerOutput\":\"Voicemeeter Out B2"),
                "回归:Voicemod麦改回阵列且输出改B2");
            // INI 格式：裸 input/output 靠麦克风+扬声器齐全的四字段上下文判定
            var iniChanges = new List<string>(); var iniUnrec = new List<string>();
            string iniFixed = SpeechTranslateConfig.ApplyDesiredSettings(
                "[audio]\r\nmic=麦克风阵列 (Intel)\r\nspeaker=CQ27G2S (NVIDIA High Definition Audio)\r\n" +
                "input=线路 (Voicemod Virtual Audio Device (WDM))\r\noutput=Voicemeeter Out B1\r\n",
                stDesired, iniChanges, iniUnrec);
            Check(iniChanges.Count == 3 && iniFixed.Contains("speaker=耳机 (EDIFIER X5 Pro)") &&
                  iniFixed.Contains("input=线路 (Virtual Audio Cable)") &&
                  iniFixed.Contains("output=Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)"),
                "INI裸input/output上下文判定改对");
            // 嵌套 messenger 段：input/output 靠段名上下文判定
            var nestChanges = new List<string>(); var nestUnrec = new List<string>();
            string nestFixed = SpeechTranslateConfig.ApplyDesiredSettings(
                "{\"microphone\":\"麦克风阵列 (Intel)\",\"speaker\":\"耳机 (EDIFIER X5 Pro)\"," +
                "\"messenger\":{\"input\":\"线路 (Voicemod Virtual Audio Device (WDM))\"," +
                "\"output\":\"Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)\"}}",
                stDesired, nestChanges, nestUnrec);
            Check(nestFixed.Contains("\"input\":\"线路 (Virtual Audio Cable)\"") &&
                  nestFixed.Contains("\"output\":\"Voicemeeter Out B2"),
                "嵌套messenger段input/output改对");
            // XML 格式
            var xmlChanges = new List<string>(); var xmlUnrec = new List<string>();
            string xmlFixed = SpeechTranslateConfig.ApplyDesiredSettings(
                "<config><mic>麦克风阵列 (Intel)</mic><speaker>CQ27G2S (NVIDIA High Definition Audio)</speaker>" +
                "<messengerInput>线路 (Voicemod Virtual Audio Device (WDM))</messengerInput>" +
                "<messengerOutput>Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)</messengerOutput></config>",
                stDesired, xmlChanges, xmlUnrec);
            Check(xmlChanges.Count == 3 && xmlFixed.Contains("<speaker>耳机 (EDIFIER X5 Pro)</speaker>") &&
                  xmlFixed.Contains("<messengerOutput>Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)</messengerOutput>"),
                "XML格式逐字段改对");
            // JSON 值中文被转义也能按字段改
            var escChanges = new List<string>(); var escUnrec = new List<string>();
            string escFixed = SpeechTranslateConfig.ApplyDesiredSettings(
                "{\"messengerInput\":\"\\u7ebf\\u8def (Voicemod Virtual Audio Device (WDM))\"}",
                stDesired, escChanges, escUnrec);
            Check(escChanges.Count == 1 && escFixed.Contains("Virtual Audio Cable") && !escFixed.Contains("Voicemod"),
                "转义中文的Voicemod值按字段改对");
            // 结构识别不了：只有设备名字符串、没有字段键 -> 不写，并逐项报没设对
            var blindChanges = new List<string>(); var blindUnrec = new List<string>();
            string blindText = "{\"devices\":[\"麦克风 (Voicemod Virtual Audio Device (WDM))\"," +
                "\"Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)\",\"Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)\"]}";
            string blindFixed = SpeechTranslateConfig.ApplyDesiredSettings(blindText, stDesired, blindChanges, blindUnrec);
            Check(blindFixed == blindText && blindChanges.Count == 0, "识别不了结构不做全文替换");
            Check(SpeechTranslateConfig.FailedDeviceItems(
                    SpeechTranslateConfig.VerifySettings(blindText, stDesired)).Count == 4,
                "识别不了结构四项全报没设对不冒充成功");
            // 已正确 / 无设备名：不改
            var okChanges = new List<string>(); var okUnrec = new List<string>();
            string okText = "{\"mic\":\"麦克风阵列 (适用于数字麦克风的英特尔® 智音技术)\",\"speaker\":\"耳机 (EDIFIER X5 Pro)\"," +
                "\"messengerInput\":\"线路 (Virtual Audio Cable)\",\"messengerOutput\":\"Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)\"}";
            Check(SpeechTranslateConfig.ApplyDesiredSettings(okText, stDesired, okChanges, okUnrec) == okText &&
                  okChanges.Count == 0, "已正确配置不重复改");
            var noneChanges = new List<string>(); var noneUnrec = new List<string>();
            string noneText = "{\"speakerId\":\"{0.0.0.00000000}.{abc}\",\"volume\":80}";
            Check(SpeechTranslateConfig.ApplyDesiredSettings(noneText, stDesired, noneChanges, noneUnrec) == noneText &&
                  noneChanges.Count == 0, "无设备名字段不乱写");
            Check(SpeechTranslateConfig.ContainsKnownDeviceString(stJson) && !SpeechTranslateConfig.ContainsKnownDeviceString(noneText),
                "已知设备字符串判定");
            Check(SpeechTranslateConfig.DeviceFieldScore(stJson) == 4 &&
                  SpeechTranslateConfig.DeviceFieldScore(blindText) == 0,
                "配置文件按设备字段数打分");
            // 文件级：备份生成、内容改好；无设备名文件不写不备份
            string stDir = Path.Combine(Path.GetTempPath(), "vms-st-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stDir);
            try
            {
                string stFile = Path.Combine(stDir, "config.json");
                File.WriteAllText(stFile, stJson, new UTF8Encoding(true));
                var fileChanges = new List<string>(); string backupPath;
                bool changed = SpeechTranslateConfig.ProcessConfigFile(stFile, headphone, line1Name, fileChanges, out backupPath);
                Check(changed && fileChanges.Count == 3, "配置文件实际写入");
                Check(backupPath != null && File.Exists(backupPath) &&
                      File.ReadAllText(backupPath, Encoding.UTF8).Contains("Voicemod"), "原配置备份生成且是旧内容");
                string after = File.ReadAllText(stFile, Encoding.UTF8);
                Check(after.Contains("Out B2") && !after.Contains("Voicemod"), "写入后内容正确");
                byte[] raw = File.ReadAllBytes(stFile);
                Check(raw.Length > 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF, "UTF8 BOM保留");
                string noneFile = Path.Combine(stDir, "other.json");
                File.WriteAllText(noneFile, noneText, Encoding.UTF8);
                var noneFileChanges = new List<string>(); string noneBackup;
                bool noneChanged = SpeechTranslateConfig.ProcessConfigFile(noneFile, headphone, line1Name, noneFileChanges, out noneBackup);
                Check(!noneChanged && noneBackup == null && File.ReadAllText(noneFile, Encoding.UTF8) == noneText,
                    "无设备名文件不写不备份");
                // 候选扫描：不限扩展名扫小文件，跳过 exe/图片等二进制与备份文件
                File.WriteAllText(Path.Combine(stDir, "skip.exe"), stJson, Encoding.UTF8);
                File.WriteAllText(Path.Combine(stDir, "skip.png"), stJson, Encoding.UTF8);
                var scanned = SpeechTranslateConfig.ScanCandidateFiles(new List<string> { stDir });
                Check(scanned.Count == 2, "候选扫描跳过二进制与备份");
            }
            finally { try { Directory.Delete(stDir, true); } catch { } }
            // v1.4：SpeechTranslate 装在 C:\\software\\SpeechTranslatePro 类自定义路径也能定位；
            // 无扩展名、UTF-16LE 无 BOM 的配置文件也能识别并替换且保持编码
            string swRoot = Path.Combine(Path.GetTempPath(), "vms-sw-" + Guid.NewGuid().ToString("N"));
            string proDir = Path.Combine(swRoot, "software", "SpeechTranslatePro");
            Directory.CreateDirectory(proDir);
            Directory.CreateDirectory(Path.Combine(swRoot, "software", "OtherApp"));
            try
            {
                var foundDirs = SpeechTranslateConfig.FindInstallDirsInRoots(
                    new List<string> { Path.Combine(swRoot, "software") });
                Check(foundDirs.Count == 1 && foundDirs[0].EndsWith("SpeechTranslatePro"),
                    "C盘software类路径定位SpeechTranslatePro");
                string noExt = Path.Combine(proDir, "settings");
                File.WriteAllBytes(noExt, Encoding.Unicode.GetBytes(stJson)); // UTF-16LE 无 BOM
                File.WriteAllText(Path.Combine(proDir, "SpeechTranslate.exe"), stJson, Encoding.UTF8);
                var proScanned = SpeechTranslateConfig.ScanCandidateFiles(foundDirs);
                Check(proScanned.Count == 1 && proScanned[0].EndsWith("settings"),
                    "无扩展名配置入选exe跳过");
                var proChanges = new List<string>(); string proBackup;
                bool proChanged = SpeechTranslateConfig.ProcessConfigFile(
                    noExt, headphone, line1Name, proChanges, out proBackup);
                Check(proChanged && proChanges.Count == 3, "无扩展名UTF16配置三处替换");
                byte[] proRaw = File.ReadAllBytes(noExt);
                string proText = Encoding.Unicode.GetString(proRaw);
                Check(proText.Contains("Out B2") && !proText.Contains("Voicemod") &&
                      proRaw.Length > 4 && proRaw[1] == 0, "UTF16编码保持且内容正确");
                Check(proBackup != null && File.Exists(proBackup), "无扩展名配置备份生成");
                Check(SpeechTranslateConfig.LooksLikeText(stJson) &&
                      !SpeechTranslateConfig.LooksLikeText("\x00\x01\x02\x03\x04\x05\x06\x07"),
                    "文本嗅探区分二进制");
            }
            finally { try { Directory.Delete(swRoot, true); } catch { } }


            // 按软件指派规则：模式 -> Chrome 输出目标，WhatsApp 输出恒 AUX，输入恒 Out B1
            Check(AppAudioRouting.BrowserOutputTarget(VoiceMode.Translate) == AppAudioRouting.EndpointTarget.Aux,
                "翻译模式Chrome输出指AUX");
            Check(AppAudioRouting.BrowserOutputTarget(VoiceMode.Normal) == AppAudioRouting.EndpointTarget.VoicemeeterInput,
                "正常模式Chrome输出回Voicemeeter Input");
            Check(AppAudioRouting.BrowserOutputTarget(VoiceMode.Share) == AppAudioRouting.EndpointTarget.VoicemeeterInput,
                "共享模式Chrome输出回Voicemeeter Input");
            Check(AppAudioRouting.WhatsAppOutputTarget(VoiceMode.Translate) == AppAudioRouting.EndpointTarget.Aux &&
                  AppAudioRouting.WhatsAppOutputTarget(VoiceMode.Normal) == AppAudioRouting.EndpointTarget.Aux &&
                  AppAudioRouting.WhatsAppOutputTarget(VoiceMode.Share) == AppAudioRouting.EndpointTarget.Aux,
                "桌面WhatsApp输出三模式恒AUX");
            Check(AppAudioRouting.InputTarget(VoiceMode.Translate) == AppAudioRouting.EndpointTarget.OutB1,
                "输入恒指Out B1");
            Check(AppAudioRouting.ClassifyProcess("WhatsApp") == AppAudioRouting.AppKind.WhatsAppDesktop &&
                  AppAudioRouting.ClassifyProcess("WhatsApp.exe") == AppAudioRouting.AppKind.WhatsAppDesktop &&
                  AppAudioRouting.ClassifyProcess("WhatsApp.Root") == AppAudioRouting.AppKind.WhatsAppDesktop &&
                  AppAudioRouting.ClassifyProcess("WhatsAppBeta.exe") == AppAudioRouting.AppKind.WhatsAppDesktop,
                "WhatsApp进程名变体匹配");
            Check(AppAudioRouting.ClassifyProcess("chrome") == AppAudioRouting.AppKind.Browser &&
                  AppAudioRouting.ClassifyProcess("chrome.exe") == AppAudioRouting.AppKind.Browser &&
                  AppAudioRouting.ClassifyProcess("msedge.exe") == AppAudioRouting.AppKind.Browser &&
                  AppAudioRouting.ClassifyProcess("firefox.exe") == AppAudioRouting.AppKind.Other &&
                  AppAudioRouting.ClassifyProcess("SpeechTranslate.exe") == AppAudioRouting.AppKind.Other,
                "Chrome/Edge进程匹配其他不误判");
            Check(AppAudioRouting.EndpointMatchesTarget("Voicemeeter AUX Input (VB-Audio Voicemeeter VAIO)",
                    AppAudioRouting.EndpointTarget.Aux) &&
                  AppAudioRouting.EndpointMatchesTarget("Voicemeeter AUX VAIO", AppAudioRouting.EndpointTarget.Aux) &&
                  !AppAudioRouting.EndpointMatchesTarget("Voicemeeter Input (VB-Audio Voicemeeter VAIO)",
                    AppAudioRouting.EndpointTarget.Aux),
                "端点匹配AUX含VAIO变体");
            Check(AppAudioRouting.EndpointMatchesTarget("Voicemeeter Input (VB-Audio Voicemeeter VAIO)",
                    AppAudioRouting.EndpointTarget.VoicemeeterInput) &&
                  !AppAudioRouting.EndpointMatchesTarget("Voicemeeter AUX Input (VB-Audio Voicemeeter VAIO)",
                    AppAudioRouting.EndpointTarget.VoicemeeterInput),
                "端点匹配Voicemeeter Input不混AUX");
            // v2.3 Teams：新旧进程名、输出三模式恒 AUX、输入恒 B1
            Check(AppAudioRouting.ClassifyProcess("ms-teams.exe") == AppAudioRouting.AppKind.Teams &&
                  AppAudioRouting.ClassifyProcess("Teams.exe") == AppAudioRouting.AppKind.Teams &&
                  AppAudioRouting.ClassifyProcess("teams") == AppAudioRouting.AppKind.Teams &&
                  AppAudioRouting.ClassifyProcess("TeamViewer.exe") == AppAudioRouting.AppKind.Other,
                "v23Teams新旧进程名匹配不误判");
            Check(AppAudioRouting.TeamsOutputTarget(VoiceMode.Translate) == AppAudioRouting.EndpointTarget.Aux &&
                  AppAudioRouting.TeamsOutputTarget(VoiceMode.Normal) == AppAudioRouting.EndpointTarget.Aux &&
                  AppAudioRouting.TeamsOutputTarget(VoiceMode.Share) == AppAudioRouting.EndpointTarget.Aux &&
                  AppAudioRouting.OutputTarget(AppAudioRouting.AppGroup.Teams, VoiceMode.Share) ==
                      AppAudioRouting.EndpointTarget.Aux,
                "v23Teams输出三模式恒AUX");
            AppAudioRouting.AppGroup grpTeamsNew, grpTeamsOld;
            Check(AppAudioRouting.GroupOfProcess("ms-teams.exe", out grpTeamsNew) &&
                  grpTeamsNew == AppAudioRouting.AppGroup.Teams &&
                  AppAudioRouting.GroupOfProcess("Teams.exe", out grpTeamsOld) &&
                  grpTeamsOld == AppAudioRouting.AppGroup.Teams &&
                  AppAudioRouting.GroupLabel(AppAudioRouting.AppGroup.Teams) == "Microsoft Teams",
                "v23Teams分组与标签");
            // 同名端点靠设备描述区分：两个「扬声器 VAIO」一个 Input 一个 AUX，捕获端 B1/B2 同理
            var dupRender = new List<CoreAudio.Endpoint>
            {
                new CoreAudio.Endpoint { Id = "{0.0.0.00000000}.{vin-id}",
                    FriendlyName = "扬声器 (VB-Audio Voicemeeter VAIO)", DeviceDesc = "Voicemeeter VAIO" },
                new CoreAudio.Endpoint { Id = "{0.0.0.00000000}.{aux-id}",
                    FriendlyName = "扬声器 (VB-Audio Voicemeeter VAIO)", DeviceDesc = "Voicemeeter AUX VAIO" },
            };
            var dupCapture = new List<CoreAudio.Endpoint>
            {
                new CoreAudio.Endpoint { Id = "{0.0.1.00000000}.{b2-id}",
                    FriendlyName = "Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)", DeviceDesc = "Voicemeeter AUX VAIO" },
                new CoreAudio.Endpoint { Id = "{0.0.1.00000000}.{b1-id}",
                    FriendlyName = "Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)", DeviceDesc = "Voicemeeter VAIO" },
            };
            CoreAudio.Endpoint rAux, rVin, rB1;
            Check(AppAudioRouting.ResolveFromLists(dupRender, dupCapture, out rAux, out rVin, out rB1) &&
                  rAux.Id.Contains("aux-id") && rVin.Id.Contains("vin-id") && rB1.Id.Contains("b1-id"),
                "v23同名端点按描述精确区分Input/AUX/B1");
            Check(AppAudioRouting.EndpointMatchesTarget("Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)",
                    AppAudioRouting.EndpointTarget.OutB1) &&
                  !AppAudioRouting.EndpointMatchesTarget("Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)",
                    AppAudioRouting.EndpointTarget.OutB1),
                "端点匹配Out B1不混B2");

            // SpeechTranslate 全项核对：无论当前什么值，识别出键就设对（期望值来自检测，不写死）
            var desired = new SpeechTranslateConfig.DesiredSettings
            {
                MicName = "麦克风阵列 (Test Array)",
                SpeakerName = "耳机 (Test Headset)",
                Line1Name = "线路 (Virtual Audio Cable)",
                OutB2Name = "Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)"
            };
            string fullJson = "{\"microphone\":\"USB 麦克风 (Other)\",\"speaker\":\"扬声器 (Some Speaker)\"," +
                "\"messengerInput\":\"线路 (Voicemod Virtual Audio Device (WDM))\"," +
                "\"messengerOutput\":\"Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)\"," +
                "\"speechRecognition\":\"在线\",\"textTranslation\":\"cloud\",\"ttsType\":\"本地\",\"volume\":80}";
            var fullChanges = new List<string>(); var fullUnrec = new List<string>();
            string fullFixed = SpeechTranslateConfig.ApplyDesiredSettings(fullJson, desired, fullChanges, fullUnrec);
            Check(fullChanges.Count == 7, "翻译全项七处全设对");
            Check(fullFixed.Contains("\"microphone\":\"麦克风阵列 (Test Array)\""), "麦克风任意错值设对");
            Check(fullFixed.Contains("\"speaker\":\"耳机 (Test Headset)\""), "扬声器任意错值设对");
            Check(fullFixed.Contains("\"speechRecognition\":\"本地\"") &&
                  fullFixed.Contains("\"textTranslation\":\"本地\"") &&
                  fullFixed.Contains("\"ttsType\":\"微软\""), "识别/翻译本地 TTS微软");
            Check(fullFixed.Contains("\"volume\":80"), "无关数值不动");
            var verifyLines = SpeechTranslateConfig.VerifySettings(fullFixed, desired);
            bool verifyAllOk = verifyLines.Count == 7;
            foreach (string vl in verifyLines) if (!vl.StartsWith("✔")) verifyAllOk = false;
            Check(verifyAllOk, "读回验证逐项全打勾");
            // 中文键名 + INI 形式
            var cnChanges = new List<string>(); var cnUnrec = new List<string>();
            string cnFixed = SpeechTranslateConfig.ApplyDesiredSettings(
                "麦克风=别的麦克风\r\n扬声器=显示器音箱 (HDMI)\r\nMessenger输入设备=线路 (Voicemod Virtual Audio Device (WDM))\r\n" +
                "Messenger输出设备=Voicemeeter Out B1\r\n语音识别=在线\r\n文字翻译=在线\r\nTTS类型=谷歌\r\n",
                desired, cnChanges, cnUnrec);
            Check(cnChanges.Count == 7 && cnFixed.Contains("麦克风=麦克风阵列 (Test Array)") &&
                  cnFixed.Contains("扬声器=耳机 (Test Headset)") && cnFixed.Contains("语音识别=本地") &&
                  cnFixed.Contains("TTS类型=微软"), "中文键名INI全项设对");
            // 识别不了的值不瞎改：数字枚举 / 设备ID
            var numChanges = new List<string>(); var numUnrec = new List<string>();
            string numJson = "{\"microphone\":\"{0.0.1.00000000}.{abc}\",\"speechRecognition\":2,\"ttsType\":1}";
            string numFixed = SpeechTranslateConfig.ApplyDesiredSettings(numJson, desired, numChanges, numUnrec);
            Check(numFixed == numJson && numChanges.Count == 0 && numUnrec.Count == 3, "数字/设备ID识别不了不瞎改");
            // 耳机未连接：扬声器项明确失败、不硬设
            var noEar = new SpeechTranslateConfig.DesiredSettings
            {
                MicName = desired.MicName, SpeakerName = "",
                Line1Name = desired.Line1Name, OutB2Name = desired.OutB2Name
            };
            var noEarLines = SpeechTranslateConfig.VerifySettings(fullFixed, noEar);
            bool earWarn = false;
            foreach (string vl in noEarLines) if (vl.Contains("扬声器") && vl.Contains("耳机未连接")) earWarn = true;
            Check(earWarn, "耳机未连接扬声器项明确提示");
            // 已全对：不重复改
            var againChanges = new List<string>(); var againUnrec = new List<string>();
            Check(SpeechTranslateConfig.ApplyDesiredSettings(fullFixed, desired, againChanges, againUnrec) == fullFixed &&
                  againChanges.Count == 0, "全对配置不重复改");


            // ---- v1.8：真机截图组合——扬声器/Messenger输入/Messenger输出已识别，
            // 只剩麦克风没设好。剩余字段推断为麦克风，四项全设对不串位 ----
            {
                // 麦克风键名认不出（unknownKey）、值是 Voicemod 麦：靠剩余字段推断
                string shotJson = "{\"unknownKey\":\"麦克风 (Voicemod Virtual Audio Device (WDM))\"," +
                    "\"speaker\":\"Speaker (Realtek(R) Audio)\"," +
                    "\"messengerInput\":\"Line 1 (Virtual Audio Cable)\"," +
                    "\"messengerOutput\":\"Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)\"}";
                var shotChanges = new List<string>(); var shotUnrec = new List<string>();
                var shotDesired = new SpeechTranslateConfig.DesiredSettings
                {
                    MicName = "麦克风阵列 (适用于数字麦克风的英特尔® 智音技术)",
                    SpeakerName = "Speaker (Realtek(R) Audio)",
                    Line1Name = "Line 1 (Virtual Audio Cable)",
                    OutB2Name = "Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)"
                };
                string shotFixed = SpeechTranslateConfig.ApplyDesiredSettings(
                    shotJson, shotDesired, shotChanges, shotUnrec);
                Check(shotFixed.Contains("\"unknownKey\":\"麦克风阵列") && !shotFixed.Contains("Voicemod"),
                    "v1.8剩余字段推断麦克风改对不串位");
                Check(shotFixed.Contains("\"speaker\":\"Speaker (Realtek(R) Audio)\"") &&
                      shotFixed.Contains("\"messengerInput\":\"Line 1 (Virtual Audio Cable)\"") &&
                      shotFixed.Contains("\"messengerOutput\":\"Voicemeeter Out B2"),
                    "v1.8其余三项保持/改对");
                Check(SpeechTranslateConfig.FailedDeviceItems(
                        SpeechTranslateConfig.VerifySettings(shotFixed, shotDesired)).Count == 0,
                    "v1.8截图组合四项读回全对");
                Check(SpeechTranslateConfig.DeviceFieldScore(shotJson) == 4,
                    "v1.8截图组合识别四字段");
                // 麦克风值连分类都分不了（无麦克风字样）时，剩余唯一设备值仍推断为麦克风
                string remainJson = "{\"device0\":\"USB Audio Device (Realtek)\"," +
                    "\"speaker\":\"Speaker (Realtek(R) Audio)\"," +
                    "\"messengerInput\":\"Line 1 (Virtual Audio Cable)\"," +
                    "\"messengerOutput\":\"Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)\"," +
                    "\"recognition\":\"本地\",\"tts\":\"微软\"}";
                var remainChanges = new List<string>(); var remainUnrec = new List<string>();
                string remainFixed = SpeechTranslateConfig.ApplyDesiredSettings(
                    remainJson, shotDesired, remainChanges, remainUnrec);
                Check(remainFixed.Contains("\"device0\":\"麦克风阵列") &&
                      remainFixed.Contains("\"recognition\":\"本地\"") &&
                      remainFixed.Contains("\"tts\":\"微软\""),
                    "v1.8剩余唯一设备值推断麦克风且非设备项不动");
                // inputDevice 键：Messenger两项已齐时是麦克风，不是 Messenger输入
                string inputDevJson = "{\"inputDevice\":\"麦克风 (Voicemod Virtual Audio Device (WDM))\"," +
                    "\"speaker\":\"Speaker (Realtek(R) Audio)\"," +
                    "\"messengerInput\":\"Line 1 (Virtual Audio Cable)\"," +
                    "\"messengerOutput\":\"Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)\"}";
                var idChanges = new List<string>(); var idUnrec = new List<string>();
                string idFixed = SpeechTranslateConfig.ApplyDesiredSettings(
                    inputDevJson, shotDesired, idChanges, idUnrec);
                Check(idFixed.Contains("\"inputDevice\":\"麦克风阵列") &&
                      idFixed.Contains("\"messengerInput\":\"Line 1 (Virtual Audio Cable)\""),
                    "v1.8 inputDevice剩余字段判麦克风不串Messenger输入");
                // 多个剩余候选（像设备选项列表）不推断不乱写
                string multiJson = "{\"a\":\"USB Audio Device (Realtek)\",\"b\":\"Intel Smart Sound Technology\"," +
                    "\"speaker\":\"Speaker (Realtek(R) Audio)\"," +
                    "\"messengerInput\":\"Line 1 (Virtual Audio Cable)\"," +
                    "\"messengerOutput\":\"Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)\"}";
                var multiChanges = new List<string>(); var multiUnrec = new List<string>();
                string multiFixed = SpeechTranslateConfig.ApplyDesiredSettings(
                    multiJson, shotDesired, multiChanges, multiUnrec);
                Check(multiFixed == multiJson && multiChanges.Count == 0,
                    "v1.8多个剩余候选不推断不乱写");
            }


            // ---- v1.8 强证据选文件：错误组合文件胜过已正确值的诱饵文件，防假阳性 ----
            {
                var evDesired = new SpeechTranslateConfig.DesiredSettings
                {
                    MicName = "麦克风阵列 (Intel)", SpeakerName = "Speaker (Realtek(R) Audio)",
                    Line1Name = "Line 1 (Virtual Audio Cable)",
                    OutB2Name = "Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)"
                };
                string realText = "{\"unknownKey\":\"麦克风 (Voicemod Virtual Audio Device (WDM))\"," +
                    "\"speaker\":\"CQ27G2S (NVIDIA High Definition Audio)\"," +
                    "\"messengerInput\":\"Line 1 (Virtual Audio Cable)\"," +
                    "\"messengerOutput\":\"Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)\"}";
                string decoyText = "{\"mic\":\"麦克风阵列 (Intel)\",\"speaker\":\"Speaker (Realtek(R) Audio)\"," +
                    "\"messengerInput\":\"Line 1 (Virtual Audio Cable)\"," +
                    "\"messengerOutput\":\"Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)\"}";
                var evReal = SpeechTranslateConfig.EvaluateCandidate("real.json", realText, evDesired, false);
                var evDecoy = SpeechTranslateConfig.EvaluateCandidate("decoy.json", decoyText, evDesired, false);
                string reason;
                var picked = SpeechTranslateConfig.ChooseBestCandidate(
                    new List<SpeechTranslateConfig.CandidateEvidence> { evDecoy, evReal }, out reason);
                Check(evReal.WrongCount >= 3 && evReal.Strong && picked != null && picked.Path == "real.json",
                    "v1.8错误组合强证据锁定真实文件胜过诱饵");
                // 在锁定文件内按字段改四项全对
                var evChanges = new List<string>(); var evUnrec = new List<string>();
                string evFixed = SpeechTranslateConfig.ApplyDesiredSettings(realText, evDesired, evChanges, evUnrec);
                Check(SpeechTranslateConfig.FailedDeviceItems(
                        SpeechTranslateConfig.VerifySettings(evFixed, evDesired)).Count == 0 &&
                      evFixed.Contains("麦克风阵列") && evFixed.Contains("Speaker (Realtek") &&
                      evFixed.Contains("Out B2") && !evFixed.Contains("Voicemod") && !evFixed.Contains("CQ27G2S"),
                    "v1.8锁定文件内四项改对");
                // 多份候选无强证据不选不乱写
                var evWeak1 = SpeechTranslateConfig.EvaluateCandidate("a.json", decoyText, evDesired, false);
                var evWeak2 = SpeechTranslateConfig.EvaluateCandidate("b.json", decoyText, evDesired, false);
                Check(SpeechTranslateConfig.ChooseBestCandidate(
                        new List<SpeechTranslateConfig.CandidateEvidence> { evWeak1, evWeak2 }, out reason) == null,
                    "v1.8多候选无强证据不乱选");
                // 学习锁定优先
                var evLearned = SpeechTranslateConfig.EvaluateCandidate("learned.json", decoyText, evDesired, true);
                var pickedLearned = SpeechTranslateConfig.ChooseBestCandidate(
                    new List<SpeechTranslateConfig.CandidateEvidence> { evReal, evLearned }, out reason);
                Check(pickedLearned != null && pickedLearned.Path == "learned.json",
                    "v1.8学习锁定路径优先");
                // 快照 diff
                var snapBefore = new Dictionary<string, string> { { "a.json", "h1|1|10" }, { "b.json", "h2|1|10" } };
                var snapAfter = new Dictionary<string, string> { { "a.json", "h1|1|10" }, { "b.json", "h3|2|11" }, { "c.json", "h4|2|5" } };
                var diff = SpeechTranslateConfig.DiffSnapshots(snapBefore, snapAfter);
                Check(diff.Count == 2 && diff.Contains("b.json") && diff.Contains("c.json"),
                    "v1.8诊断学习快照diff");
            }

            // ---- v1.6 常驻监测状态机（mock 指派）----
            {
                var mon = new AppAudioRouting.AppMonitor();
                var empty = new Dictionary<AppAudioRouting.AppGroup, List<int>>();
                foreach (var g in AppAudioRouting.AllGroups) empty[g] = new List<int>();
                int assignCalls = 0;
                AppAudioRouting.AssignFunc failAssign = (g, pid, m) =>
                { assignCalls++; return new AppAudioRouting.AssignOutcome(false, false, "系统返回码 0x80070057（没音频会话）"); };
                var tick0 = mon.Tick(VoiceMode.Translate, empty, new HashSet<int>(), failAssign);
                Check(tick0.Of(AppAudioRouting.AppGroup.Chrome).State == AppAudioRouting.AssignState.WaitingApp &&
                      tick0.Of(AppAudioRouting.AppGroup.WhatsAppDesktop).State == AppAudioRouting.AssignState.WaitingApp &&
                      assignCalls == 0, "监测:应用没打开等待且不指派");
                // Chrome 打开但没会话：先试一次，失败进等待会话，不每轮乱重试
                var chromeOnly = new Dictionary<AppAudioRouting.AppGroup, List<int>>(empty);
                chromeOnly[AppAudioRouting.AppGroup.Chrome] = new List<int> { 111 };
                var tick1 = mon.Tick(VoiceMode.Translate, chromeOnly, new HashSet<int>(), failAssign);
                Check(tick1.Of(AppAudioRouting.AppGroup.Chrome).State == AppAudioRouting.AssignState.WaitingSession &&
                      assignCalls == 1, "监测:打开没会话试一次后等待会话");
                var tick2 = mon.Tick(VoiceMode.Translate, chromeOnly, new HashSet<int>(), failAssign);
                Check(assignCalls == 1, "监测:没会话不每轮重试");
                // 会话出现：立刻重试并成功（带读回验证），之后不再反复调用
                AppAudioRouting.AssignFunc okAssign = (g, pid, m) =>
                { assignCalls++; return new AppAudioRouting.AssignOutcome(true, true, ""); };
                var tick3 = mon.Tick(VoiceMode.Translate, chromeOnly, new HashSet<int> { 111 }, okAssign);
                Check(tick3.Of(AppAudioRouting.AppGroup.Chrome).State == AppAudioRouting.AssignState.Assigned &&
                      tick3.Of(AppAudioRouting.AppGroup.Chrome).Verified && assignCalls == 2,
                    "监测:会话出现自动指派成功已验证");
                var tick4 = mon.Tick(VoiceMode.Translate, chromeOnly, new HashSet<int> { 111 }, okAssign);
                Check(assignCalls == 2 && !tick4.Changed, "监测:成功后不反复调用");
                // 切模式：同一进程重新指派（Chrome 输出目标随模式变）
                var tick5 = mon.Tick(VoiceMode.Normal, chromeOnly, new HashSet<int> { 111 }, okAssign);
                Check(assignCalls == 3 && tick5.Of(AppAudioRouting.AppGroup.Chrome).State ==
                      AppAudioRouting.AssignState.Assigned, "监测:切模式重新指派");
                // 进程退出再打开（新 pid）：重新指派
                var chromeNew = new Dictionary<AppAudioRouting.AppGroup, List<int>>(empty);
                chromeNew[AppAudioRouting.AppGroup.Chrome] = new List<int> { 222 };
                mon.Tick(VoiceMode.Normal, chromeNew, new HashSet<int> { 222 }, okAssign);
                Check(assignCalls == 4, "监测:应用重开新进程重新指派");
                // 有会话但指派一直失败：FailedRetry 且隔轮重试
                var mon2 = new AppAudioRouting.AppMonitor();
                int failCalls = 0;
                AppAudioRouting.AssignFunc alwaysFail = (g, pid, m) =>
                { failCalls++; return new AppAudioRouting.AssignOutcome(false, false, "接口不可用"); };
                var waOnly = new Dictionary<AppAudioRouting.AppGroup, List<int>>(empty);
                waOnly[AppAudioRouting.AppGroup.WhatsAppDesktop] = new List<int> { 333 };
                var ft1 = mon2.Tick(VoiceMode.Translate, waOnly, new HashSet<int> { 333 }, alwaysFail);
                Check(ft1.Of(AppAudioRouting.AppGroup.WhatsAppDesktop).State ==
                      AppAudioRouting.AssignState.FailedRetry, "监测:有会话指派失败进自动重试");
                mon2.Tick(VoiceMode.Translate, waOnly, new HashSet<int> { 333 }, alwaysFail);
                Check(failCalls == 2, "监测:失败后有会话每轮重试");
                // 已下发未验证也算配置好并如实标注
                var mon3 = new AppAudioRouting.AppMonitor();
                var ut = mon3.Tick(VoiceMode.Translate, waOnly, new HashSet<int> { 333 },
                    (g, pid, m) => new AppAudioRouting.AssignOutcome(true, false, ""));
                Check(ut.Of(AppAudioRouting.AppGroup.WhatsAppDesktop).State ==
                      AppAudioRouting.AssignState.Assigned &&
                      !ut.Of(AppAudioRouting.AppGroup.WhatsAppDesktop).Verified &&
                      ut.Of(AppAudioRouting.AppGroup.WhatsAppDesktop).Detail.Contains("已下发未验证"),
                    "监测:读回验证不了标注已下发未验证");
                AppAudioRouting.AppGroup grpEdge, grpChrome, grpWa, grpFx;
                bool edgeOk = AppAudioRouting.GroupOfProcess("msedge.exe", out grpEdge);
                bool chromeOk = AppAudioRouting.GroupOfProcess("chrome.exe", out grpChrome);
                bool waOk = AppAudioRouting.GroupOfProcess("WhatsApp.Root", out grpWa);
                bool fxOk = AppAudioRouting.GroupOfProcess("firefox.exe", out grpFx);
                Check(edgeOk && grpEdge == AppAudioRouting.AppGroup.Edge, "group-edge");
                Check(chromeOk && grpChrome == AppAudioRouting.AppGroup.Chrome, "group-chrome");
                Check(waOk && grpWa == AppAudioRouting.AppGroup.WhatsAppDesktop, "group-whatsapp");
                Check(!fxOk, "group-firefox-other");
                Check(AppAudioRouting.EndpointIdEquals("{0.0.0.00000000}.{ABC}", "{0.0.0.00000000}.{abc}") &&
                      !AppAudioRouting.EndpointIdEquals(null, "{x}") &&
                      !AppAudioRouting.EndpointIdEquals("{a}", "{b}"), "读回端点ID比较");
            }
            // ---- v1.6 开机自启（内存 mock 注册表）----
            {
                var store = new DictionaryRunStore();
                string exe = @"C:\Tools\VoiceModeSwitcher.exe";
                Check(!AutoStartManager.IsEnabled(store, exe), "自启:默认关");
                Check(AutoStartManager.SetEnabled(store, exe, true) &&
                      AutoStartManager.IsEnabled(store, exe) &&
                      store.Get(AutoStartManager.ValueName) == "\"" + exe + "\" --tray",
                    "自启:开启写Run带--tray进托盘");
                Check(AutoStartManager.SetEnabled(store, exe, false) &&
                      !AutoStartManager.IsEnabled(store, exe) &&
                      store.Get(AutoStartManager.ValueName) == null, "自启:关闭删除Run值");
            }
            // ---- 三模式整套来回切换无残留（Voicemeeter 路由 + 应用指派目标 + 翻译软件静音）----
            {
                // 模拟整套状态：每切一个模式，按 ModeLogic 参数 + 指派目标 + 静音规则重算全套
                Func<VoiceMode, Controls, string> wholeSet = (mode, ctl) =>
                {
                    var p = ModeLogic.BuildParameters(mode, ctl);
                    bool translatorMuted = mode != VoiceMode.Translate;
                    return "micMute=" + P(p, "Strip[0].Mute") + " micB1=" + P(p, "Strip[0].B1") +
                           " engMute=" + P(p, "Strip[2].Mute") + " engB1=" + P(p, "Strip[2].B1") +
                           " webA1=" + P(p, "Strip[3].A1") + " webB1=" + P(p, "Strip[3].B1") +
                           " otherA1=" + P(p, "Strip[4].A1") + " otherB2=" + P(p, "Strip[4].B2") +
                           " chromeOut=" + AppAudioRouting.OutputTarget(AppAudioRouting.AppGroup.Chrome, mode) +
                           " edgeOut=" + AppAudioRouting.OutputTarget(AppAudioRouting.AppGroup.Edge, mode) +
                           " waOut=" + AppAudioRouting.OutputTarget(AppAudioRouting.AppGroup.WhatsAppDesktop, mode) +
                           " translatorMuted=" + translatorMuted;
                };
                var ctlT = new Controls { WebOn = false };
                var ctlN = new Controls { WebOn = false };
                var ctlS = new Controls { WebOn = true };
                string setT = wholeSet(VoiceMode.Translate, ctlT);
                string setN = wholeSet(VoiceMode.Normal, ctlN);
                string setS = wholeSet(VoiceMode.Share, ctlS);
                Check(setT.Contains("micMute=1") && setT.Contains("engB1=1") && setT.Contains("otherB2=1") &&
                      setT.Contains("otherA1=0") && setT.Contains("chromeOut=Aux") &&
                      setT.Contains("waOut=Aux") && setT.Contains("translatorMuted=False"),
                    "整套翻译:中文静音英语进B1对方进B2浏览器指AUX解除静音");
                Check(setN.Contains("micMute=0") && setN.Contains("micB1=1") && setN.Contains("engMute=1") &&
                      setN.Contains("webB1=0") && setN.Contains("otherA1=1") && setN.Contains("otherB2=0") &&
                      setN.Contains("chromeOut=VoicemeeterInput") && setN.Contains("edgeOut=VoicemeeterInput") &&
                      setN.Contains("waOut=Aux") && setN.Contains("translatorMuted=True"),
                    "整套正常:原声进B1网页不给对方浏览器回Input翻译软件静音");
                Check(setS.Contains("micB1=1") && setS.Contains("webB1=1") && setS.Contains("engMute=1") &&
                      setS.Contains("otherA1=1") && setS.Contains("otherB2=0") &&
                      setS.Contains("chromeOut=VoicemeeterInput") && setS.Contains("translatorMuted=True"),
                    "整套共享:原声加网页进B1翻译软件静音");
                // 来回切一圈回到翻译，整套状态与最初完全一致（无残留）
                string backT = wholeSet(VoiceMode.Translate, ctlT);
                Check(backT == setT, "整套来回切换回翻译无残留");
                // 监测层随模式来回切：Chrome 目标 Aux->Input->Input->Aux，WhatsApp 恒 Aux
                var monAll = new AppAudioRouting.AppMonitor();
                var targets = new List<string>();
                AppAudioRouting.AssignFunc record = (g, pid, m) =>
                {
                    targets.Add(AppAudioRouting.GroupLabel(g) + "=" +
                                AppAudioRouting.OutputTarget(g, m));
                    return new AppAudioRouting.AssignOutcome(true, true, "");
                };
                var allPids = new Dictionary<AppAudioRouting.AppGroup, List<int>>
                {
                    { AppAudioRouting.AppGroup.WhatsAppDesktop, new List<int> { 401 } },
                    { AppAudioRouting.AppGroup.Chrome, new List<int> { 402 } },
                    { AppAudioRouting.AppGroup.Edge, new List<int> { 403 } },
                    { AppAudioRouting.AppGroup.Teams, new List<int> { 404 } },
                };
                var allSessions = new HashSet<int> { 401, 402, 403, 404 };
                monAll.Tick(VoiceMode.Translate, allPids, allSessions, record);
                monAll.Tick(VoiceMode.Normal, allPids, allSessions, record);
                monAll.Tick(VoiceMode.Share, allPids, allSessions, record);
                monAll.Tick(VoiceMode.Translate, allPids, allSessions, record);
                Check(targets.Contains("Chrome 网页版=Aux") &&
                      targets.Contains("Chrome 网页版=VoicemeeterInput") &&
                      targets.Contains("Edge 网页版=Aux") &&
                      targets.Contains("桌面 WhatsApp=Aux") &&
                      !targets.Contains("桌面 WhatsApp=VoicemeeterInput") &&
                      targets.Contains("Microsoft Teams=Aux") &&
                      !targets.Contains("Microsoft Teams=VoicemeeterInput"),
                    "监测整套:浏览器随模式Aux/Input来回WhatsApp/Teams恒Aux");
                Check(targets.Count == 16, "监测整套:每切模式四组各重新指派一次");
            }


            // ---- v1.7 真机修复回归 ----
            {
                // 耳机下拉「线路」：裸线路是虚拟线，不进真实候选；HardwareId 共用时按名字对
                Check(DeviceMatcher.IsVirtual("线路") && DeviceMatcher.IsVirtual("线路 (Virtual Audio Cable)"),
                    "v17裸线路判虚拟设备");
                var spkList = new List<DeviceInfo>
                {
                    new DeviceInfo { Name = "线路", HardwareId = "SHARED", Type = 3 },
                    new DeviceInfo { Name = "Speaker (Realtek(R) Audio)", HardwareId = "SHARED", Type = 3 },
                    new DeviceInfo { Name = "CQ27G2S (NVIDIA High Definition Audio)", HardwareId = "SHARED", Type = 3 },
                };
                var spkReal = DeviceMatcher.RealCandidates(spkList);
                bool hasLine = false;
                foreach (DeviceInfo d in spkReal) if (d.Name == "线路") hasLine = true;
                Check(!hasLine && spkReal.Count == 2, "v17耳机候选排除裸线路");
                Check(DeviceMatcher.Match(spkReal, "Speaker (Realtek(R) Audio)", "SHARED").Name.Contains("Realtek"),
                    "v17共用HardwareId按名字同步下拉");
                // SpeechTranslate 未知键名：靠设备值+顺序推断四字段
                string unknownKeys = "{\"a\":\"麦克风阵列 (Intel)\",\"b\":\"Speaker (Realtek(R) Audio)\"," +
                    "\"c\":\"线路 (Voicemod Virtual Audio Device (WDM))\",\"d\":\"Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)\"}";
                var ukChanges = new List<string>(); var ukUnrec = new List<string>();
                string ukFixed = SpeechTranslateConfig.ApplyDesiredSettings(unknownKeys, desired, ukChanges, ukUnrec);
                Check(SpeechTranslateConfig.DeviceFieldScore(unknownKeys) == 4, "v17未知键名按值推断四字段");
                Check(ukFixed.Contains("耳机 (Test Headset)") && ukFixed.Contains("线路 (Virtual Audio Cable)") &&
                      ukFixed.Contains("Out B2") && !ukFixed.Contains("Voicemod") && !ukFixed.Contains("Out B1"),
                    "v17未知键名四项改对不串位");
                Check(SpeechTranslateConfig.FailedDeviceItems(
                    SpeechTranslateConfig.VerifySettings(ukFixed, desired)).Count == 0,
                    "v17未知键名读回四项全对");
                // 数组形式存四项也能推断，麦克风 Voicemod 改回阵列
                string arrayCfg = "[\"麦克风 (Voicemod Virtual Audio Device (WDM))\",\"Speaker (Realtek(R) Audio)\"," +
                    "\"Line 1 (Virtual Audio Cable)\",\"Voicemeeter Out B1\"]";
                var arrChanges = new List<string>(); var arrUnrec = new List<string>();
                string arrFixed = SpeechTranslateConfig.ApplyDesiredSettings(arrayCfg, desired, arrChanges, arrUnrec);
                Check(arrFixed.Contains("麦克风阵列 (Test Array)") && arrFixed.Contains("Out B2") &&
                      !arrFixed.Contains("Voicemod"), "v17数组配置推断改对");
                // 设备选项列表（同类候选太多）不推断、不乱写
                string optionsCfg = "{\"options\":[\"麦克风 A\",\"麦克风 B\",\"麦克风 C\",\"Speaker A\",\"Speaker B\",\"Speaker C\"," +
                    "\"Line 1 (Virtual Audio Cable)\",\"Voicemeeter Out B1\"]}";
                var optChanges = new List<string>(); var optUnrec = new List<string>();
                string optFixed = SpeechTranslateConfig.ApplyDesiredSettings(optionsCfg, desired, optChanges, optUnrec);
                Check(optFixed == optionsCfg && optChanges.Count == 0, "v17设备选项列表不推断不乱写");
                var keySamples = SpeechTranslateConfig.ExtractKeySamples("{\"alpha\":1,\"beta\":\"x\"}\r\ngamma=2\r\n", 24);
                Check(keySamples.Contains("alpha") && keySamples.Contains("beta") && keySamples.Contains("gamma"),
                    "v17候选键名样本提取");
                // Chrome 多进程：只指派有音频会话的进程，组内一个成功即配好
                var monChrome = new AppAudioRouting.AppMonitor();
                var chromePids = new Dictionary<AppAudioRouting.AppGroup, List<int>>();
                foreach (var g in AppAudioRouting.AllGroups) chromePids[g] = new List<int>();
                chromePids[AppAudioRouting.AppGroup.Chrome] = new List<int> { 111, 222, 333 };
                var triedPids = new List<int>();
                var chromeTick = monChrome.Tick(VoiceMode.Translate, chromePids,
                    new HashSet<int> { 222 }, (g, pid, m) =>
                    {
                        triedPids.Add(pid);
                        return new AppAudioRouting.AssignOutcome(true, true, "");
                    });
                Check(chromeTick.Of(AppAudioRouting.AppGroup.Chrome).State ==
                      AppAudioRouting.AssignState.Assigned && triedPids.Count == 1 && triedPids[0] == 222,
                    "v17Chrome只指派有会话进程组内成功");
                // 没会话多进程：只试代表进程，不逐个报失败
                var monChrome2 = new AppAudioRouting.AppMonitor();
                var tried2 = new List<int>();
                var chromeTick2 = monChrome2.Tick(VoiceMode.Translate, chromePids,
                    new HashSet<int>(), (g, pid, m) =>
                    {
                        tried2.Add(pid);
                        return new AppAudioRouting.AssignOutcome(false, false, "还没开始播放或通话，开始后会自动配置好");
                    });
                Check(CoreAudio.WrapEndpointId("{0.0.0.00000000}.{ABC}", CoreAudio.ERender) ==
                      @"\\?\SWD#MMDEVAPI#{0.0.0.00000000}.{ABC}#{e6327cad-dcec-4949-ae8a-991e976a79d2}" &&
                      CoreAudio.WrapEndpointId("{0.0.1.00000000}.{ABC}", CoreAudio.ECapture)
                          .EndsWith("#{2eef81be-33fa-4800-9670-1cd474972c3f}") &&
                      CoreAudio.UnwrapEndpointId(CoreAudio.WrapEndpointId("{0.0.0.00000000}.{ABC}", CoreAudio.ERender)) ==
                      "{0.0.0.00000000}.{ABC}",
                    "v17端点ID包装MMDEVAPI形式");
                Check(tried2.Count == 1 && tried2[0] == 111 &&
                      chromeTick2.Of(AppAudioRouting.AppGroup.Chrome).State ==
                      AppAudioRouting.AssignState.WaitingSession &&
                      !chromeTick2.Of(AppAudioRouting.AppGroup.Chrome).Detail.Contains("0x"),
                    "v17Chrome没会话只试代表进程文案无返回码");
            }


            // ---- v2.0 多设备电脑模拟：评分透明、耳麦配对、拿不准确认 ----
            {
                Func<string, string, DeviceInfo> micDev = (name, hid) =>
                    new DeviceInfo { Name = name, HardwareId = hid, Type = 3, IsInput = true };
                Func<string, string, DeviceInfo> spkDev = (name, hid) =>
                    new DeviceInfo { Name = name, HardwareId = hid, Type = 3, IsInput = false };

                // 台式机多耳机多麦多音响：系统默认阵列 + EDIFIER 耳机明显领先，全自动不确认
                var deskMics = new List<DeviceInfo> {
                    micDev("麦克风 (Realtek Audio)", "D-M1"),
                    micDev("麦克风阵列 (Intel Smart Sound)", "D-M2"),
                    micDev("麦克风 (USB Webcam)", "D-M3") };
                var deskSpks = new List<DeviceInfo> {
                    spkDev("CQ27G2S (NVIDIA High Definition Audio)", "D-S1"),
                    spkDev("扬声器 (Realtek Audio)", "D-S2"),
                    spkDev("耳机 (EDIFIER X5 Pro)", "D-S3"),
                    spkDev("扬声器 (USB Speaker)", "D-S4") };
                var desk = DeviceMatcher.SelectPair(deskMics, deskSpks,
                    "麦克风阵列 (Intel Smart Sound)", "扬声器 (Realtek Audio)", "", "", "", "", null, null);
                Check(desk.Mic.Name.Contains("阵列") && desk.Speaker.Name.Contains("EDIFIER") && !desk.NeedsConfirmation,
                    "v20台式机多设备明显领先全自动");
                Check(DeviceMatcher.DescribeCandidates("麦克风", desk.MicCandidates, desk.Mic).Contains("系统默认麦克风") &&
                      DeviceMatcher.DescribeCandidates("耳机/音箱", desk.SpeakerCandidates, desk.Speaker).Contains("显示器/HDMI 音箱"),
                    "v20评分透明写清理由和候选");

                // 两副同类 USB 耳麦评分相同：拿不准，必须确认
                var twinMics = new List<DeviceInfo> {
                    micDev("耳麦麦克风 (Logitech H390 USB Headset)", "T-M1"),
                    micDev("耳麦麦克风 (Plantronics C3220 USB Headset)", "T-M2") };
                var twinSpks = new List<DeviceInfo> {
                    spkDev("耳机 (Logitech H390 USB Headset)", "T-S1"),
                    spkDev("耳机 (Plantronics C3220 USB Headset)", "T-S2"),
                    spkDev("扬声器 (Realtek Audio)", "T-S3") };
                var twin = DeviceMatcher.SelectPair(twinMics, twinSpks, "", "", "", "", "", "", null, null);
                Check(twin.NeedsConfirmation && twin.PairBonus > 0, "v20两副同类耳麦评分接近要求确认");
                // 确认保存后（saved HardwareId+名字）以后自动用，不再确认
                var twinSaved = DeviceMatcher.SelectPair(twinMics, twinSpks, "", "",
                    twinMics[1].Name, twinMics[1].HardwareId, twinSpks[1].Name, twinSpks[1].HardwareId, null, null);
                Check(!twinSaved.NeedsConfirmation && twinSaved.Mic.HardwareId == "T-M2" &&
                      twinSaved.Speaker.HardwareId == "T-S2" && twinSaved.UsedSavedMic && twinSaved.UsedSavedSpeaker,
                    "v20确认保存后自动用不再确认");

                // USB 耳麦成对胜过阵列+音箱组合
                var pairMics = new List<DeviceInfo> {
                    micDev("麦克风阵列 (Intel Smart Sound)", "P-M1"),
                    micDev("耳麦麦克风 (Logitech H390 USB Headset)", "P-M2") };
                var pairSpks = new List<DeviceInfo> {
                    spkDev("扬声器 (Realtek Audio)", "P-S1"),
                    spkDev("耳机 (Logitech H390 USB Headset)", "P-S2") };
                var paired = DeviceMatcher.SelectPair(pairMics, pairSpks,
                    "麦克风阵列 (Intel Smart Sound)", "扬声器 (Realtek Audio)", "", "", "", "", null, null);
                Check(paired.Mic.HardwareId == "P-M2" && paired.Speaker.HardwareId == "P-S2" &&
                      paired.PairBonus >= 160 && !paired.NeedsConfirmation,
                    "v20USB耳麦成对优先");

                // 蓝牙耳机：Hands-Free 麦 + Stereo 耳机同品牌型号成对
                var btMics = new List<DeviceInfo> {
                    micDev("麦克风阵列 (Intel Smart Sound)", "B-M1"),
                    micDev("耳麦 (Sony WH-1000XM5 Hands-Free AG Audio)", "B-M2") };
                var btSpks = new List<DeviceInfo> {
                    spkDev("扬声器 (Realtek Audio)", "B-S1"),
                    spkDev("耳机 (Sony WH-1000XM5 Stereo)", "B-S2") };
                var bt = DeviceMatcher.SelectPair(btMics, btSpks, "", "扬声器 (Realtek Audio)",
                    "", "", "", "", null, null);
                Check(bt.Mic.HardwareId == "B-M2" && bt.Speaker.HardwareId == "B-S2" && bt.PairBonus > 0,
                    "v20蓝牙耳麦成对");

                // 只有音箱：选系统默认音箱并可警告（非显示器），不误选显示器音箱
                var onlySpkMics = new List<DeviceInfo> { micDev("麦克风 (Realtek Audio)", "O-M1") };
                var onlySpks = new List<DeviceInfo> {
                    spkDev("CQ27G2S (NVIDIA High Definition Audio)", "O-S1"),
                    spkDev("扬声器 (Realtek Audio)", "O-S2"),
                    spkDev("扬声器 (USB Speaker)", "O-S3") };
                var onlySpk = DeviceMatcher.SelectPair(onlySpks.Count > 0 ? onlySpkMics : onlySpkMics, onlySpks,
                    "", "扬声器 (Realtek Audio)", "", "", "", "", null, null);
                Check(onlySpk.Speaker.HardwareId == "O-S2" && !DeviceMatcher.IsHeadphone(onlySpk.Speaker.Name),
                    "v20只有音箱选默认音箱避开显示器");

                // 已断开设备降分：同名耳机不在已连接名单时选已连接的
                var discSpks = new List<DeviceInfo> {
                    spkDev("耳机 (Old Bluetooth Headset)", "X-S1"),
                    spkDev("耳机 (USB Headset)", "X-S2") };
                var disc = DeviceMatcher.SelectPair(onlySpkMics, discSpks, "", "", "", "", "", "",
                    new List<string> { "麦克风 (Realtek Audio)" },
                    new List<string> { "耳机 (USB Headset)" });
                Check(disc.Speaker.HardwareId == "X-S2" &&
                      DeviceMatcher.DescribeCandidates("耳机/音箱", disc.SpeakerCandidates, disc.Speaker).Contains("可能已断开"),
                    "v20已断开设备降分并写明");

                // 虚拟设备永不进整套选择
                var virtMics = new List<DeviceInfo> {
                    micDev("麦克风 (Voicemod Virtual Audio Device (WDM))", "V-M1"),
                    micDev("麦克风 (Realtek Audio)", "V-M2") };
                var virtSpks = new List<DeviceInfo> {
                    spkDev("Voicemeeter Input (VB-Audio Voicemeeter VAIO)", "V-S1"),
                    spkDev("耳机 (USB Headset)", "V-S2") };
                var virt = DeviceMatcher.SelectPair(virtMics, virtSpks, "", "", "", "", "", "", null, null);
                Check(virt.Mic.HardwareId == "V-M2" && virt.Speaker.HardwareId == "V-S2",
                    "v20虚拟设备不进选择");
            }


            // ---- v2.0 预检 / 官方安装 / 重启续跑 / 设备实测 ----
            {
                var preFull = ComponentSetup.BuildPreflight(true, true, true, true, true, true, 2, 3, true, true);
                Check(!preFull.MissingInstallable && preFull.Teams && preFull.Lines().Count == 10 &&
                      string.Join("\n", preFull.Lines().ToArray()).Contains("Microsoft Teams"),
                    "v23预检齐全含Teams不缺组件");
                var preMissing = ComponentSetup.BuildPreflight(false, false, false, false, false, false, 0, 1, false);
                Check(preMissing.MissingInstallable &&
                      string.Join("\n", preMissing.Lines().ToArray()).Contains("缺 Voicemeeter Banana") &&
                      string.Join("\n", preMissing.Lines().ToArray()).Contains("不自动下载"),
                    "v20预检缺什么列清且翻译软件不自动下载");
                // 官方下载链接解析：只认 vb-audio.com，拒绝第三方镜像
                string bananaHtml = "<a href=\"https://download.vb-audio.com/Download_CABLE/VoicemeeterSetup_v2130.zip\">zip</a>" +
                                    "<a href=\"https://evil.example.com/VoicemeeterSetup_v9999.zip\">mirror</a>";
                Check(ComponentSetup.ParseOfficialDownloadUrl(bananaHtml, @"VoicemeeterSetup[^""']*\.zip") ==
                      "https://download.vb-audio.com/Download_CABLE/VoicemeeterSetup_v2130.zip",
                    "v20官方Banana下载链接解析");
                string cableHtml = "<a href=\"/Download_CABLE/VBCABLE_Driver_Pack45.zip\">zip</a>";
                Check(ComponentSetup.ParseOfficialDownloadUrl(cableHtml, @"VBCABLE_Driver_Pack[^""']*\.zip") ==
                      "https://vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack45.zip",
                    "v20官方VB-CABLE下载链接解析");
                Check(!ComponentSetup.IsOfficialVbAudioUrl("https://vb-audio.com.evil.example.com/x.zip") &&
                      !ComponentSetup.IsOfficialVbAudioUrl("http://download.vb-audio.com/x.zip"),
                    "v20拒绝非官方/非https下载链接");
                // 安装状态机 + 重启续跑 mock
                string stateTmp = Path.Combine(Path.GetTempPath(), "vms-install-" + Guid.NewGuid().ToString("N") + ".ini");
                var installState = new ComponentSetup.InstallState
                { Stage = "waiting-reboot", PendingBanana = true, PendingLine1 = true, CreatedUtc = "2026-12-07T00:00:00Z" };
                installState.SaveTo(stateTmp);
                var loadedState = ComponentSetup.InstallState.LoadFrom(stateTmp);
                Check(loadedState != null && loadedState.Stage == "waiting-reboot" &&
                      loadedState.PendingBanana && loadedState.PendingLine1, "v20安装状态保存恢复");
                Check(ComponentSetup.DecideResumeAction(loadedState, true, true) == "resume-configure",
                    "v20重启后组件齐全自动续跑配置");
                Check(ComponentSetup.DecideResumeAction(loadedState, true, false) == "install-missing",
                    "v20重启后仍缺组件继续安装");
                Check(ComponentSetup.DecideResumeAction(null, true, true) == "none", "v20无安装状态不动作");
                try { File.Delete(stateTmp); } catch { }
                // 安装包里找 setup 程序（64 位优先 x64）
                string setupDir = Path.Combine(Path.GetTempPath(), "vms-setup-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(setupDir);
                File.WriteAllText(Path.Combine(setupDir, "VBCABLE_Setup.exe"), "");
                File.WriteAllText(Path.Combine(setupDir, "VBCABLE_Setup_x64.exe"), "");
                File.WriteAllText(Path.Combine(setupDir, "VoicemeeterSetup.exe"), "");
                string foundCable = ComponentSetup.FindSetupExe(setupDir, false);
                Check(foundCable != null && (!Environment.Is64BitOperatingSystem || foundCable.Contains("x64")),
                    "v20安装包找VB-CABLE setup");
                Check((ComponentSetup.FindSetupExe(setupDir, true) ?? "").Contains("VoicemeeterSetup"),
                    "v20安装包找Banana setup");
                try { Directory.Delete(setupDir, true); } catch { }
                // 麦克风实测判定：选中台有信号锁定 / 别的台有信号建议换 / 都没信号
                var peaksOk = new List<DeviceTest.MicPeak> {
                    new DeviceTest.MicPeak { Name = "耳麦麦克风", Peak = 0.40f },
                    new DeviceTest.MicPeak { Name = "麦克风阵列", Peak = 0.05f } };
                Check(DeviceTest.DecideMicTest("耳麦麦克风", peaksOk) == "selected-ok", "v20麦克风实测选中台有信号");
                Check(DeviceTest.DecideMicTest("麦克风阵列", peaksOk) == "suggest:耳麦麦克风",
                    "v20麦克风实测建议有信号那台");
                var peaksNone = new List<DeviceTest.MicPeak> {
                    new DeviceTest.MicPeak { Name = "耳麦麦克风", Peak = 0.001f } };
                Check(DeviceTest.DecideMicTest("耳麦麦克风", peaksNone) == "no-signal", "v20麦克风实测无信号明说");
            }


            // ---- v2.1 A1 输出失效自动修复（空/断开/打不开/蓝牙黑名单/节流/切回）----
            {
                Func<string, string, DeviceInfo> outDev = (name, hid) =>
                    new DeviceInfo { Name = name, HardwareId = hid, Type = 3, IsInput = false };
                var wired = outDev("耳机 (USB Headset)", "A1-W");
                var oldWired = outDev("耳机 (Old USB Headset)", "A1-OLD");
                var bt = outDev("耳机 (JLab GO Pop+)", "A1-BT");
                var spk = outDev("扬声器 (Realtek Audio)", "A1-SPK");
                var disp = outDev("CQ27G2S (NVIDIA High Definition Audio)", "A1-DISP");
                var virt = outDev("Voicemeeter Input (VB-Audio Voicemeeter VAIO)", "A1-VIN");
                DateTime t0 = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
                Func<A1OutputRepairer, MockVoicemeeterClient, List<DeviceInfo>, List<string>, string, DateTime, A1Result> ensure =
                    (rep, m, outs, conn, saved, now) =>
                        rep.Ensure(m, outs, conn, () => "", saved, "", false, now, 0);
                Func<MockVoicemeeterClient, string, MockVoicemeeterClient> setA1 = (m, name) =>
                { m.Strings["Bus[0].Device.name"] = name; return m; };

                // 健康判定四态
                string evalReason;
                Check(A1OutputRepairer.Evaluate(true, "", new List<DeviceInfo> { wired },
                    new List<string> { wired.Name }, out evalReason) == A1State.Empty, "v21A1为空判定");
                Check(A1OutputRepairer.Evaluate(true, oldWired.Name, new List<DeviceInfo> { wired },
                    new List<string> { wired.Name }, out evalReason) == A1State.Disconnected, "v21A1断开判定");
                Check(A1OutputRepairer.Evaluate(false, "", new List<DeviceInfo> { wired },
                    new List<string> { wired.Name }, out evalReason) == A1State.OpenFailed, "v21A1读回报错判定打开失败");
                Check(A1OutputRepairer.Evaluate(true, wired.Name, new List<DeviceInfo> { wired },
                    new List<string> { wired.Name }, out evalReason) == A1State.Healthy, "v21A1正常判定");
                Check(DeviceMatcher.IsBluetoothLike(bt.Name, bt.HardwareId) &&
                      !DeviceMatcher.IsBluetoothLike(wired.Name, wired.HardwareId), "v21蓝牙耳机识别JLab");

                // A1 为空 -> 自动改选已连接有线耳机（避开显示器音箱/虚拟），重启+读回验证
                var mockEmpty = setA1(new MockVoicemeeterClient(), "");
                var rEmpty = ensure(new A1OutputRepairer(), mockEmpty,
                    new List<DeviceInfo> { disp, wired, virt },
                    new List<string> { disp.Name, wired.Name, virt.Name }, "", t0);
                string rbEmpty; mockEmpty.GetString("Bus[0].Device.name", out rbEmpty);
                Check(rEmpty.Action == A1Action.Repaired && rEmpty.Candidate.Name == wired.Name &&
                      rEmpty.Verified && rbEmpty == wired.Name && mockEmpty.RestartCount == 1 &&
                      rEmpty.Message.Contains("已自动修复"), "v21A1为空自动改选读回验证");

                // A1 断开 -> 改选已连接耳机；原耳机插回 -> 自动切回
                var repDisc = new A1OutputRepairer();
                var mockDisc = setA1(new MockVoicemeeterClient(), oldWired.Name);
                var rDisc = ensure(repDisc, mockDisc,
                    new List<DeviceInfo> { spk, wired }, new List<string> { spk.Name, wired.Name },
                    oldWired.Name, t0);
                Check(rDisc.Action == A1Action.Repaired && rDisc.Candidate.Name == wired.Name &&
                      mockDisc.RestartCount == 1, "v21A1断开自动改选");
                var rBack = ensure(repDisc, mockDisc,
                    new List<DeviceInfo> { spk, wired, oldWired },
                    new List<string> { spk.Name, wired.Name, oldWired.Name },
                    oldWired.Name, t0.AddSeconds(30));
                string rbBack; mockDisc.GetString("Bus[0].Device.name", out rbBack);
                Check(rBack.Action == A1Action.SwitchedBack && rbBack == oldWired.Name &&
                      mockDisc.RestartCount == 2, "v21原耳机插回自动切回");

                // A1 正常 -> 不动作、不重启
                var mockOk = setA1(new MockVoicemeeterClient(), wired.Name);
                var rOk = ensure(new A1OutputRepairer(), mockOk,
                    new List<DeviceInfo> { wired, spk }, new List<string> { wired.Name, spk.Name },
                    wired.Name, t0);
                Check(rOk.Action == A1Action.None && mockOk.RestartCount == 0 &&
                      mockOk.Strings["Bus[0].Device.name"] == wired.Name, "v21A1正常不动作");

                // 蓝牙耳机打不开（读回报错，保存设备即蓝牙）-> 黑名单+改选有线，提示蓝牙问题
                var repBt = new A1OutputRepairer();
                var mockBt = setA1(new MockVoicemeeterClient(), bt.Name);
                mockBt.FailBusReadCount = 1;
                var rBt = ensure(repBt, mockBt,
                    new List<DeviceInfo> { bt, wired, spk },
                    new List<string> { bt.Name, wired.Name, spk.Name }, bt.Name, t0);
                Check(rBt.Action == A1Action.Repaired && rBt.Candidate.Name == wired.Name &&
                      repBt.IsBlacklisted(bt.Name) && rBt.Message.Contains("蓝牙耳机") &&
                      rBt.Message.Contains("不再自动选"), "v21蓝牙打不开黑名单改选有线");

                // 蓝牙断连 -> 改选有线；蓝牙重连也不自动切回（黑名单）
                var repBtDisc = new A1OutputRepairer();
                var mockBtDisc = setA1(new MockVoicemeeterClient(), bt.Name);
                var rBtDisc = ensure(repBtDisc, mockBtDisc,
                    new List<DeviceInfo> { bt, wired, spk },
                    new List<string> { wired.Name, spk.Name }, bt.Name, t0);
                Check(rBtDisc.Action == A1Action.Repaired && rBtDisc.Candidate.Name == wired.Name &&
                      repBtDisc.IsBlacklisted(bt.Name), "v21蓝牙断连改选有线");
                var rBtBack = ensure(repBtDisc, mockBtDisc,
                    new List<DeviceInfo> { bt, wired, spk },
                    new List<string> { bt.Name, wired.Name, spk.Name }, bt.Name, t0.AddSeconds(30));
                Check(rBtBack.Action == A1Action.None && mockBtDisc.RestartCount == 1,
                    "v21失效蓝牙重连不自动切回");

                // 只剩失效蓝牙+显示器音箱 -> 不硬选、不重启、只提示一次
                var repOnly = new A1OutputRepairer();
                var mockOnly = setA1(new MockVoicemeeterClient(), bt.Name);
                var rOnly1 = ensure(repOnly, mockOnly,
                    new List<DeviceInfo> { bt, disp }, new List<string> { disp.Name }, bt.Name, t0);
                var rOnly2 = ensure(repOnly, mockOnly,
                    new List<DeviceInfo> { bt, disp }, new List<string> { disp.Name },
                    bt.Name, t0.AddSeconds(3));
                Check(rOnly1.Action == A1Action.NeedsUser && rOnly1.ShouldNotify &&
                      rOnly1.Message.Contains("蓝牙耳机") && rOnly1.Message.Contains("连上耳机") &&
                      !rOnly2.ShouldNotify && mockOnly.RestartCount == 0,
                    "v21只剩失效蓝牙提示连有线且只提示一次");

                // 两台同分有线耳机拿不准 -> 需用户确认，不硬选不重启
                var twinA = outDev("耳机 (USB Headset A)", "A1-TA");
                var twinB = outDev("耳机 (USB Headset B)", "A1-TB");
                var mockTwin = setA1(new MockVoicemeeterClient(), "");
                var rTwin = ensure(new A1OutputRepairer(), mockTwin,
                    new List<DeviceInfo> { twinA, twinB },
                    new List<string> { twinA.Name, twinB.Name }, "", t0);
                Check(rTwin.Action == A1Action.NeedsUser && mockTwin.RestartCount == 0,
                    "v21评分接近需确认不硬选");

                // 修复失败节流：读回不对 -> 失败；2.5 秒后监测轮不重试不重启；退避后才重试
                var repFail = new A1OutputRepairer();
                var mockFail = setA1(new MockVoicemeeterClient(), "");
                mockFail.BusReadbackOverride = "别的设备 (XXX)";
                var rFail1 = ensure(repFail, mockFail,
                    new List<DeviceInfo> { wired }, new List<string> { wired.Name }, "", t0);
                var rFail2 = ensure(repFail, mockFail,
                    new List<DeviceInfo> { wired }, new List<string> { wired.Name }, "",
                    t0.AddSeconds(3));
                var rFail3 = ensure(repFail, mockFail,
                    new List<DeviceInfo> { wired }, new List<string> { wired.Name }, "",
                    t0.AddSeconds(31));
                Check(rFail1.Action == A1Action.Failed && !rFail1.Verified &&
                      rFail2.Action == A1Action.Throttled && rFail3.Action == A1Action.Failed &&
                      mockFail.RestartCount == 2, "v21修复失败节流退避不反复重启");

                // 修复选设备优先有线；只有蓝牙且 A1 为空（非失效）照常选蓝牙，不误黑名单
                var mockPrefer = setA1(new MockVoicemeeterClient(), "");
                var rPrefer = ensure(new A1OutputRepairer(), mockPrefer,
                    new List<DeviceInfo> { bt, wired }, new List<string> { bt.Name, wired.Name }, "", t0);
                Check(rPrefer.Action == A1Action.Repaired && rPrefer.Candidate.Name == wired.Name,
                    "v21修复优先有线耳机");
                var repBtOnly = new A1OutputRepairer();
                var mockBtOnly = setA1(new MockVoicemeeterClient(), "");
                var rBtOnly = ensure(repBtOnly, mockBtOnly,
                    new List<DeviceInfo> { bt }, new List<string> { bt.Name }, "", t0);
                Check(rBtOnly.Action == A1Action.Repaired && rBtOnly.Candidate.Name == bt.Name &&
                      !repBtOnly.IsBlacklisted(bt.Name), "v21只有蓝牙且未失效照常选");
            }


            // ---- v2.5 信号链自检 + SpeechTranslate 本地优先 ----
            {
                var snapOk = new SignalChain.Snapshot
                {
                    VmConnected = true, MicName = "麦克风阵列", MicSignalSampled = true, MicPeak = 0.4f,
                    CableRenderName = "Line 1 (Virtual Audio Cable)",
                    CableCaptureName = "Line 1 (Virtual Audio Cable)",
                    Strip2Name = "Line 1 (Virtual Audio Cable)",
                    EnglishRouteOk = true, EnglishDetail = "合成英语进 B1",
                    OtherRouteOk = true, OtherDetail = "对方声音进 B2",
                    A1Ok = true, A1Name = "耳机 (Test)",
                    TranslatorRunning = true,
                    TranslatorLines = new List<string> { "✔ 麦克风 已设好", "✔ 文字翻译 已设好" }
                };
                snapOk.Apps.Add(new SignalChain.AppItem { Label = "Microsoft Teams",
                    Status = SignalChain.ItemStatus.Pass, Detail = "已配置好" });
                var repOk = SignalChain.Evaluate(snapOk);
                Check(repOk.AllPass && repOk.Summary().Contains("全部通过"), "v25信号链全通才报全部通过");
                // v2.4 真机断点：Line 1 配 CABLE Output 必须打叉并指出修法
                snapOk.Strip2Name = "CABLE Output (VB-Audio Virtual Cable)";
                var repPair = SignalChain.Evaluate(snapOk);
                Check(repPair.HasFail && repPair.Summary().Contains("虚拟线配对") &&
                      string.Join("\n", repPair.Lines().ToArray()).Contains("一键配置"),
                      "v25虚拟线配对不一致打叉指出断点");
                snapOk.Strip2Name = "Line 1 (Virtual Audio Cable)";
                // 没打开的应用是待办不是失败，不假报也不吓人
                snapOk.Apps[0].Status = SignalChain.ItemStatus.Pending;
                snapOk.Apps[0].Detail = "没打开，打开后自动配置";
                var repPending = SignalChain.Evaluate(snapOk);
                Check(!repPending.HasFail && repPending.HasPending &&
                      repPending.Summary().Contains("打开后会自动配置"), "v25应用没打开算待办不算失败");
                // 麦克风没信号打叉；一键配置后未采样只算待确认
                snapOk.MicPeak = 0.001f;
                Check(SignalChain.Evaluate(snapOk).HasFail, "v25麦克风没信号打叉");
                snapOk.MicSignalSampled = false; snapOk.MicPeak = -1;
                Check(!SignalChain.Evaluate(snapOk).HasFail, "v25未采样麦克风不误报失败");
                // 文字翻译 Google 可自动改本地（v2.5 真机现状）
                var gDesired = new SpeechTranslateConfig.DesiredSettings
                {
                    MicName = "麦克风阵列", SpeakerName = "耳机 (Test)",
                    Line1Name = "Line 1 (Virtual Audio Cable)",
                    OutB2Name = "Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)"
                };
                var gChanges = new List<string>(); var gUnrec = new List<string>();
                string gFixed = SpeechTranslateConfig.ApplyDesiredSettings(
                    "{\"textTranslation\":\"Google\",\"speechRecognition\":\"在线\",\"ttsType\":\"谷歌\"}",
                    gDesired, gChanges, gUnrec);
                Check(gFixed.Contains("\"textTranslation\":\"本地\"") &&
                      gFixed.Contains("\"speechRecognition\":\"本地\"") &&
                      gFixed.Contains("\"ttsType\":\"微软\""), "v25文字翻译Google自动改本地");
                string gHint = SpeechTranslateConfig.NonDeviceHint(
                    SpeechTranslateConfig.SettingId.TextTranslation, "Google");
                Check(gHint.Contains("联网") && gHint.Contains("手动"), "v25Google改不动时提示联网与手动改法");
            }


            // ---- v2.5 电脑类型 + 声音设备清理 ----
            {
                Check(PcTypeDetector.Classify(new List<int> { 9 }, true).Kind == PcKind.Laptop,
                      "v25笔记本机箱识别");
                Check(PcTypeDetector.Classify(new List<int> { 3 }, false).Kind == PcKind.Desktop,
                      "v25台式机箱识别");
                Check(PcTypeDetector.Classify(new List<int>(), true).Kind == PcKind.Laptop,
                      "v25有电池判笔记本");
                Check(PcTypeDetector.Classify(new List<int>(), null).Kind == PcKind.Unknown,
                      "v25信号不足不硬判");
                var lapMic = DeviceMatcher.ScoreMic(
                    new DeviceInfo { Name = "麦克风阵列 (Intel)", Type = 3 }, "", "", "", null, PcKind.Laptop);
                var deskMic = DeviceMatcher.ScoreMic(
                    new DeviceInfo { Name = "麦克风阵列 (Intel)", Type = 3 }, "", "", "", null, PcKind.Desktop);
                Check(lapMic.Score > deskMic.Score && lapMic.ReasonText.Contains("笔记本"),
                      "v25笔记本阵列优先台式机降权");
                var eps = new List<CoreAudio.Endpoint>
                {
                    new CoreAudio.Endpoint { Id = "1", FriendlyName = "麦克风 (Voicemod Virtual Audio Device)", Flow = 1, State = 1 },
                    new CoreAudio.Endpoint { Id = "2", FriendlyName = "CQ27G2S (NVIDIA High Definition Audio)", Flow = 0, State = 1 },
                    new CoreAudio.Endpoint { Id = "3", FriendlyName = "CABLE In 16ch (VB-Audio Virtual Cable)", Flow = 0, State = 1 },
                    new CoreAudio.Endpoint { Id = "4", FriendlyName = "Voicemeeter Input (VB-Audio Voicemeeter VAIO)", Flow = 0, State = 1 },
                    new CoreAudio.Endpoint { Id = "5", FriendlyName = "Line 1 (Virtual Audio Cable)", Flow = 0, State = 1 },
                    new CoreAudio.Endpoint { Id = "6", FriendlyName = "CABLE Input (VB-Audio Virtual Cable)", Flow = 0, State = 1 },
                    new CoreAudio.Endpoint { Id = "7", FriendlyName = "耳机 (JLab GO Pop+)", Flow = 0, State = 1 },
                    new CoreAudio.Endpoint { Id = "8", FriendlyName = "麦克风阵列 (Intel)", Flow = 1, State = 1 },
                    new CoreAudio.Endpoint { Id = "9", FriendlyName = "Speaker (Realtek Audio)", Flow = 0, State = 1 },
                    new CoreAudio.Endpoint { Id = "10", FriendlyName = "线路 (Voicemod Virtual Audio Device)", Flow = 0, State = 2 },
                };
                var picked = EndpointCleanup.Pick(eps,
                    new List<string> { "麦克风阵列 (Intel)", "耳机 (JLab GO Pop+)" });
                Check(picked.Count == 3, "v25只禁用Voicemod/显示器/16ch三类");
                bool touchedProtected = false;
                foreach (var pc in picked) if (pc.Id == "4" || pc.Id == "5" || pc.Id == "6" ||
                    pc.Id == "7" || pc.Id == "8" || pc.Id == "9") touchedProtected = true;
                Check(!touchedProtected, "v25绝不碰在用麦耳机与虚拟线端点");
                var round = EndpointCleanup.ParseBackup(EndpointCleanup.SerializeBackup(picked));
                Check(round.Count == 3 && round[0].Id == picked[0].Id && round[0].State == 1,
                      "v25禁用备份可往返恢复");
            }


            // ---- v2.5 双模式迁移 + 等比例缩放 ----
            {
                string tmpCfg = Path.Combine(Path.GetTempPath(), "vms-selftest-migrate-" + Guid.NewGuid().ToString("N") + ".ini");
                File.WriteAllText(tmpCfg, "Mode=2\r\nWebOnShare=1\r\nWebOnNormal=0\r\n", Encoding.UTF8);
                var migrated = AppConfig.LoadFrom(tmpCfg);
                Check(migrated.Mode == VoiceMode.Normal && migrated.WebOnByMode[1],
                      "v25旧共享模式迁移为正常加网页开关开");
                try { File.Delete(tmpCfg); } catch { }
                Check(WindowFit.ScaleFor(new Rectangle(0, 0, 1920, 1040), new Size(640, 872)) == 1f,
                      "v25大屏保持设计尺寸不放大");
                float smallScale = WindowFit.ScaleFor(new Rectangle(0, 0, 1024, 680), new Size(640, 872));
                Check(smallScale > 0.7f && smallScale < 0.75f, "v25小屏等比例缩小");
                Check(WindowFit.ScaleFor(new Rectangle(0, 0, 400, 400), new Size(640, 872)) == 0.6f,
                      "v25极小屏缩放有下限不变形");
            }

            // ---- v2.2 窗口分辨率适配 ----
            {
                var work1080 = new Rectangle(0, 0, 1920, 1040);
                var fitBig = WindowFit.FitSize(new Size(640, 872), new Size(420, 480), work1080);
                Check(fitBig.Width == 640 && fitBig.Height == 872, "v22大屏保持设计尺寸");
                var workSmall = new Rectangle(0, 0, 1024, 680); // 小分辨率/任务栏占高
                var fitSmall = WindowFit.FitSize(new Size(640, 872), new Size(420, 480), workSmall);
                Check(fitSmall.Width == 640 && fitSmall.Height == 672, "v22小屏高度钳制在工作区内");
                var work150 = new Rectangle(0, 0, 1280, 680); // 1920x1080@150% 逻辑工作区约1280x680
                var fit150 = WindowFit.FitSize(new Size(960, 1308), new Size(420, 480), work150);
                Check(fit150.Width == 960 && fit150.Height == 672, "v22高缩放150%不超出工作区");
                var fitTiny = WindowFit.FitSize(new Size(640, 872), new Size(420, 480), new Rectangle(0, 0, 400, 400));
                Check(fitTiny.Width == 392 && fitTiny.Height == 392, "v22工作区比最小尺寸还小时以工作区为准");
                var locOff = WindowFit.FitLocation(new Point(5000, 5000), new Size(640, 672), workSmall);
                Check(locOff.X == 384 && locOff.Y == 8, "v22记住的位置失效拉回可见区");
                var locCenter = WindowFit.CenterLocation(new Size(640, 672), workSmall);
                Check(locCenter.X == 192 && locCenter.Y == 4, "v22无保存位置时居中");
                string tmpWin = Path.Combine(Path.GetTempPath(), "vms-selftest-win-" + Guid.NewGuid().ToString("N") + ".ini");
                var cfgWin = new AppConfig { MainWinX = 10, MainWinY = 20, MainWinW = 500, MainWinH = 600,
                    WizardWinX = 30, WizardWinY = 40, WizardWinW = 560, WizardWinH = 640 };
                cfgWin.SaveTo(tmpWin);
                var loadedWin = AppConfig.LoadFrom(tmpWin);
                Check(loadedWin.MainWinW == 500 && loadedWin.MainWinH == 600 &&
                      loadedWin.WizardWinW == 560 && loadedWin.WizardWinH == 640, "v22窗口大小位置配置存取");
                try { File.Delete(tmpWin); } catch { }
            }



            // ---- v2.7 回退修复回归 ----
            {
                Check(AppAudioRouting.OutputTarget(AppAudioRouting.AppGroup.Teams, VoiceMode.Translate)
                      == AppAudioRouting.EndpointTarget.Aux, "v27翻译模式Teams输出AUX");
                Check(AppAudioRouting.OutputTarget(AppAudioRouting.AppGroup.Teams, VoiceMode.Normal)
                      == AppAudioRouting.EndpointTarget.Aux, "v27正常模式Teams输出恒AUX");
                Check(AppAudioRouting.OutputTarget(AppAudioRouting.AppGroup.WhatsAppDesktop, VoiceMode.Translate)
                      == AppAudioRouting.EndpointTarget.Aux, "v27翻译模式WhatsApp输出AUX");
                Check(AppAudioRouting.OutputTarget(AppAudioRouting.AppGroup.Chrome, VoiceMode.Translate)
                      == AppAudioRouting.EndpointTarget.Aux &&
                      AppAudioRouting.OutputTarget(AppAudioRouting.AppGroup.Chrome, VoiceMode.Normal)
                      == AppAudioRouting.EndpointTarget.VoicemeeterInput, "v27浏览器翻译AUX正常Input");
                Check(AppAudioRouting.InputTarget(VoiceMode.Translate) == AppAudioRouting.EndpointTarget.OutB1,
                      "v27输入恒OutB1");
                var p27 = ModeLogic.BuildParameters(VoiceMode.Translate, new Controls());
                Check(p27["Strip[4].A1"] == 0 && p27["Strip[4].B2"] == 1 && p27["Strip[4].B1"] == 0,
                      "v27翻译模式对方路只进B2不进A1");
                // 耳机硬优先：外放是系统默认且以前确认过，也不能排在已连接耳机前面
                var spk27 = DeviceMatcher.ScoreSpeaker(
                    new DeviceInfo { Name = "Speaker (Realtek(R) Audio)", Type = 3 },
                    "Speaker (Realtek(R) Audio)", "Speaker (Realtek(R) Audio)", "",
                    new List<string> { "Speaker (Realtek(R) Audio)", "耳机 (EDIFIER X5 Pro)" });
                var hp27 = DeviceMatcher.ScoreSpeaker(
                    new DeviceInfo { Name = "耳机 (EDIFIER X5 Pro)", Type = 3 },
                    "Speaker (Realtek(R) Audio)", "Speaker (Realtek(R) Audio)", "",
                    new List<string> { "Speaker (Realtek(R) Audio)", "耳机 (EDIFIER X5 Pro)" });
                Check(hp27.Score > spk27.Score, "v27耳机优先于外放音箱");
                var pair27 = DeviceMatcher.SelectPair(
                    new List<DeviceInfo> { new DeviceInfo { Name = "麦克风阵列 (Intel)", Type = 3 } },
                    new List<DeviceInfo> {
                        new DeviceInfo { Name = "Speaker (Realtek(R) Audio)", Type = 3 },
                        new DeviceInfo { Name = "耳机 (EDIFIER X5 Pro)", Type = 3 } },
                    "麦克风阵列 (Intel)", "Speaker (Realtek(R) Audio)", "", "",
                    "Speaker (Realtek(R) Audio)", "",
                    new List<string> { "麦克风阵列 (Intel)" },
                    new List<string> { "Speaker (Realtek(R) Audio)", "耳机 (EDIFIER X5 Pro)" },
                    PcKind.Laptop);
                Check(pair27.Speaker != null && DeviceMatcher.IsHeadphone(pair27.Speaker.Name),
                      "v27整套选择耳机不选外放");
                // 端点解析精确名优先：Input 在前、AUX 在后也不能把 AUX 解析成 Input
                CoreAudio.Endpoint aux27, vin27, b127;
                bool ok27 = AppAudioRouting.ResolveFromLists(
                    new List<CoreAudio.Endpoint> {
                        new CoreAudio.Endpoint { Id = "vin", FriendlyName = "Voicemeeter Input (VB-Audio Voicemeeter VAIO)", DeviceDesc = "Voicemeeter VAIO" },
                        new CoreAudio.Endpoint { Id = "aux", FriendlyName = "Voicemeeter AUX Input (VB-Audio Voicemeeter VAIO)", DeviceDesc = "Voicemeeter AUX VAIO" } },
                    new List<CoreAudio.Endpoint> {
                        new CoreAudio.Endpoint { Id = "b2", FriendlyName = "Voicemeeter Out B2 (VB-Audio Voicemeeter VAIO)" },
                        new CoreAudio.Endpoint { Id = "b1", FriendlyName = "Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)" } },
                    out aux27, out vin27, out b127);
                Check(ok27 && aux27.Id == "aux" && vin27.Id == "vin" && b127.Id == "b1",
                      "v27端点精确解析AUX不混Input");
            }

            // ---- v2.6 自动更新 ----
            {
                Check(AutoUpdater.CompareVersions("2.6.0", "2.5.0") > 0, "v26新版大于旧版");
                Check(AutoUpdater.CompareVersions("2.6", "2.6.0") == 0, "v26段数不同补零相等");
                Check(AutoUpdater.CompareVersions("v2.10.0", "2.9.9") > 0, "v26版本号按数字比不按字符串");
                Check(AutoUpdater.CompareVersions("2.5.9", "2.6.0") < 0, "v26旧版小于新版");
                Check(AutoUpdater.IsNewer("2.8.0", AutoUpdater.CurrentVersion), "v26清单新版判定更新");
                Check(!AutoUpdater.IsNewer(AutoUpdater.CurrentVersion, AutoUpdater.CurrentVersion),
                      "v26同版不重复更新");
                string goodSha = new string('a', 64);
                var manifest = AutoUpdater.ParseManifest(
                    "{\"version\":\"2.7.0\",\"download_url\":\"https://github.com/yixiulab/VoiceModeSwitcher/raw/main/VoiceModeSwitcher.exe\",\"sha256\":\"" + goodSha + "\",\"notes\":\"测试\"}");
                Check(manifest != null && manifest.Version == "2.7.0" && manifest.Sha256 == goodSha,
                      "v26清单解析正常");
                Check(AutoUpdater.ParseManifest("{\"version\":\"2.7.0\"}") == null,
                      "v26清单缺哈希拒绝更新");
                Check(AutoUpdater.ParseManifest(
                    "{\"version\":\"2.7.0\",\"download_url\":\"https://evil.example.com/yixiulab/VoiceModeSwitcher/x.exe\",\"sha256\":\"" + goodSha + "\"}") == null,
                      "v26清单指向非GitHub拒绝更新");
                Check(AutoUpdater.ParseManifest("不是json") == null, "v26清单乱码拒绝更新");
                Check(AutoUpdater.IsTrustedDownloadUrl(AutoUpdater.DefaultDownloadUrl),
                      "v26官方下载地址可信");
                Check(!AutoUpdater.IsTrustedDownloadUrl("http://github.com/yixiulab/VoiceModeSwitcher/raw/main/VoiceModeSwitcher.exe"),
                      "v26非https拒绝");
                string tmpExe = Path.Combine(Path.GetTempPath(), "vms-selftest-update-" + Guid.NewGuid().ToString("N") + ".exe");
                File.WriteAllBytes(tmpExe, new byte[] { 1, 2, 3, 4, 5 });
                string realSha = AutoUpdater.Sha256OfFile(tmpExe);
                Check(AutoUpdater.VerifyHash(tmpExe, realSha), "v26哈希校验通过");
                Check(AutoUpdater.VerifyHash(tmpExe, realSha.ToUpperInvariant()), "v26哈希大小写不敏感");
                Check(!AutoUpdater.VerifyHash(tmpExe, goodSha), "v26哈希不一致拒绝安装");
                Check(!AutoUpdater.VerifyHash(tmpExe + ".不存在", realSha), "v26文件不存在校验失败");
                try { File.Delete(tmpExe); } catch { }
                Check(AutoUpdater.ShouldRollback(false, 1000), "v26复制失败回滚旧版");
                Check(AutoUpdater.ShouldRollback(true, 0), "v26新文件为空回滚旧版");
                Check(!AutoUpdater.ShouldRollback(true, 1000), "v26替换成功不回滚");
                string script = AutoUpdater.BuildUpdateScript(1234,
                    @"C:\软件\VoiceModeSwitcher.exe", @"C:\Temp\new.exe",
                    @"C:\软件\VoiceModeSwitcher.exe.bak", "--updated 2.7.0");
                Check(script.Contains("VoiceModeSwitcher.exe.bak") && script.Contains(":rollback") &&
                      script.Contains("--updated 2.7.0") && script.Contains("1234"),
                      "v26替换脚本含备份回滚重启");
                Check(AutoUpdater.CheckDue(DateTime.MinValue, DateTime.UtcNow), "v26没查过立即查");
                Check(!AutoUpdater.CheckDue(DateTime.UtcNow.AddHours(-1), DateTime.UtcNow),
                      "v26一小时前查过不重复查");
                Check(AutoUpdater.CheckDue(DateTime.UtcNow.AddHours(-25), DateTime.UtcNow),
                      "v26超过一天再查");
                string tmpCfgU = Path.Combine(Path.GetTempPath(), "vms-selftest-upd-" + Guid.NewGuid().ToString("N") + ".ini");
                var cfgU = new AppConfig { AutoUpdate = false, LastUpdateCheckTicks = 123456789 };
                cfgU.SaveTo(tmpCfgU);
                var loadedU = AppConfig.LoadFrom(tmpCfgU);
                Check(!loadedU.AutoUpdate && loadedU.LastUpdateCheckTicks == 123456789,
                      "v26自动更新开关与检查时间配置存取");
                Check(new AppConfig().AutoUpdate, "v26自动更新默认开");
                try { File.Delete(tmpCfgU); } catch { }
            }

            Console.WriteLine(failures == 0 ? "SELFTEST ALL PASS" : "SELFTEST FAILURES=" + failures);
            return failures == 0 ? 0 : 1;
        }
    }

    internal static class Program
    {
        [DllImport("kernel32.dll")] private static extern bool FreeConsole();
        [STAThread]
        private static int Main(string[] args)
        {
            Log.Init(AppConfig.ConfigDir);
            foreach (string a in args)
            {
                if (a == "--selftest")
                {
                    int code = SelfTest.Run();
                    Log.Write("selftest exit=" + code);
                    return code;
                }
            }
            bool startInTray = false;
            string updatedFrom = "";
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--tray") startInTray = true;
                if (args[i] == "--updated" && i + 1 < args.Length) updatedFrom = args[i + 1];
            }
            FreeConsole();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var cfg = AppConfig.Load();
            var vm = new VoicemeeterClient();
            bool connected = vm.Connect();
            Log.Write("启动 版本=" + AutoUpdater.CurrentVersion + " connected=" + connected + " type=" + vm.VoicemeeterType + " err=" + vm.LastError);
            // 设备匹配自检：麦克风不在强制向导重选；耳机不在不弹向导，
            // A1 自动修复会改选已连接耳机/音箱（原耳机插回自动切回），托盘常驻不打扰。
            if (connected && cfg.WizardDone)
            {
                bool micOk = DeviceMatcher.Match(vm.InputDevices(), cfg.MicName, cfg.MicHardwareId) != null;
                bool spkOk = DeviceMatcher.Match(vm.OutputDevices(), cfg.SpeakerName, cfg.SpeakerHardwareId) != null;
                if (!micOk)
                {
                    Log.Write("已保存麦克风找不到了，重新向导");
                    cfg.WizardDone = false;
                }
                else if (!spkOk)
                    Log.Write("已保存耳机不在，A1 自动修复将改选已连接设备，不弹向导");
            }
            using (var form = new MainForm(vm, cfg, startInTray, updatedFrom))
            {
                Application.Run(form);
            }
            vm.Dispose();
            return 0;
        }
    }
}
