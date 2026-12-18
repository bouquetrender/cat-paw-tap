# cat-paw-tap · 猫爪连点

一款给 Bongo Cat 用的 Windows 键盘连点工具。选择一个功能键，设好每秒敲击次数，按 **F8** 就能随时暂停或继续。最小化后也能用。

<p align="center">
  <img src="docs/preview.png" width="388" alt="猫爪连点窗口，示例中选择 F15，每秒 5 次，已发送 128 次。">
</p>

## 从源码开始

在装有 .NET Framework 4.8 的 Windows 10 或 11 上，下载并解压 [源码 ZIP](https://github.com/bouquetrender/cat-paw-tap/archive/refs/heads/main.zip)，在项目根目录打开 PowerShell，运行

```powershell
.\build.ps1
```

生成的 **PawTap.exe** 是独立程序，可直接双击运行。构建脚本使用 .NET Framework 自带的 C# 编译器，无需 Visual Studio 或额外的 NuGet 包。

## 使用

首次打开时，程序会等待同一 Windows 会话中的 `BongoCat.exe` 启动，检测到游戏后以每秒 5 次的速度模拟 F15。取消勾选「打开工具时自动开始」，下次打开时就可以手动启动。

| 操作 | 效果 |
| --- | --- |
| 选择 F13 至 F24 | 切换模拟按键，实体键盘无需带有该键 |
| 点击 − 或 ＋ | 在每秒 1 至 10 次之间调整目标速度，运行时也可调节 |
| 按 F8 | 全局暂停或继续。如果快捷键被占用，会尝试 Ctrl + Alt + F8，以界面为准 |
| 按 Esc | 工具在前台且下拉菜单已关闭时暂停 |
| 关闭游戏、锁屏或休眠 | 暂停发送，回来后可手动继续 |
| 关闭工具 | 停止发送并退出 |

> **前台应用也可能收到按键。** 程序通过 Windows `SendInput` 发送系统按键，请选择未绑定快捷操作的功能键。检测到按住 Ctrl、Alt、Shift、Win 或所选功能键时，程序会暂时跳过发送。

窗口里的「本次已发送」只统计工具发出的按键。游戏同时响应鼠标和键盘，显示的数字可能不同。系统负载也会影响实际速度。

## 本地数据与测试

程序不联网，不记录输入的文字，也不修改游戏文件。修改设置时，仅将功能键、速度和自动开始选项保存在 `%LOCALAPPDATA%\PawTap\options.ini`。

运行以下命令测试等待游戏、切换按键、调速、暂停、退出与发送失败等行为。测试使用模拟键盘和模拟游戏进程，不向系统发送按键。

```powershell
.\qa\Run.ps1
```

界面布局在 [Main.xaml](Main.xaml)，窗口与热键逻辑在 [App.cs](App.cs)，按键计时和游戏检测在 [Tapper.cs](Tapper.cs)。[MakeIcon.cs](MakeIcon.cs) 可重新生成程序图标。

## 许可

本项目采用 [MIT 许可证](LICENSE)。这是独立开发的第三方工具，与 Bongo Cat 官方无关联。
