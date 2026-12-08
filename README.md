# 一键声音模式 VoiceModeSwitcher

Windows 小软件，一键切换三种声音模式，配合 Voicemeeter Banana 和 SpeechTranslate 使用：

- **翻译模式**：对方只听合成英语，不听中文；你听对方的中文译文
- **正常模式**：对方听你的原声，你听对方原声，网页声音只给你自己
- **共享模式**：对方听你的原声加网页声音，关麦和关网页声互不影响

## 下载测试

下载 [VoiceModeSwitcher.exe](VoiceModeSwitcher.exe)，双击打开，点「一键配置」。

软件会自动检测电脑上的组件和设备：缺 Voicemeeter Banana / VB-CABLE 会引导从官方站安装；多耳机多麦克风自动选、拿不准请你确认一次；桌面 WhatsApp、Chrome、Edge 网页版声音自动指派；SpeechTranslate 四项设备自动设置。

## 说明

- 需要 Windows 10/11，.NET Framework 系统自带，不用另装运行时
- 翻译模式请戴耳机，外放会回环
- 测试版：不同电脑设备差异大，配不好时点向导里的「导出诊断日志」，把日志发回排查
- 源码在 `src/Program.cs`，`build.bat` 可自行编译
