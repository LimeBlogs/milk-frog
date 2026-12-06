<div align="center">

<img src="resources/main_body.png" alt="MilkFrog" width="160" />

# MilkFrog 奶蛙桌宠

**一只蹲在 Windows 桌面上的 Q 弹奶蛙，点它就变扁回弹，不吃内存，闲着几乎不占 CPU。**

<p>
  <img src="https://img.shields.io/badge/.NET%20Framework-4.6.2-512BD4?style=flat-square&logo=dotnet" alt=".NET Framework 4.6.2" />
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6?style=flat-square&logo=windows" alt="Windows" />
  <img src="https://img.shields.io/badge/Dependencies-Zero-2EA44F?style=flat-square" alt="Zero Dependencies" />
  <img src="https://img.shields.io/badge/Idle%20CPU-0%25-FF9800?style=flat-square" alt="Idle CPU 0%" />
</p>

</div>

---

## 这是个啥

一个用原生 WinForms 写的轻量 Windows 桌宠，基于 .NET Framework 4.6.2，零第三方依赖。图片和音效全都直接打进单个 `MilkFrog.exe` 里，拷过去双击就能跑。

## 能干嘛

- **点它变扁回弹**：戳一下压扁再晃着弹回来，连点直接打断越戳越扁，自带 4 档回弹手感。
- **多种音效**：支持呱、木鱼、铃声、1 到 10 顺序铃声、我真没胖、嗷；切到木鱼模式时，每点一下头顶都会往上飘 `功德 +1`。
- **长按大笑**：按住 1 秒不放会播放大笑 GIF 和笑声，鼠标和触控屏都顺手，播完自动恢复。
- **钢琴模式**：一键放出一排 8 只奶蛙，头顶标着 `Do Re Mi Fa Sol La Si Do↑`，每只对应一个音，支持快速连弹和触控多指和弦。
- **无限加一**：托盘里点加一或在正中间加一就能一直放新蛙，多只共享资源不怎么涨内存。
- **干干净净**：透明贴图无锯齿，点它不抢当前窗口焦点，待机时 CPU 占用基本为 0%，所有设置全收在右下角系统托盘里。

## 怎么操作

- **左键 / 手指轻点**：戳扁奶蛙并播放音效
- **按住拖动**：挪到屏幕任意位置
- **按住 1 秒**：触发大笑动画和音频
- **右键某只蛙**：关闭这一只或整组钢琴蛙
- **右键托盘青蛙图标**：切换音效、大小、手感、置顶、静音、加一、开关钢琴模式、查看关于或退出

## 自己编译

Windows 10/11 自带的 .NET Framework `MSBuild.exe` 就能直接编，不用装 Visual Studio：

```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe" .\MilkFrog.csproj /p:Configuration=Release /t:Rebuild
```

成品在 `bin\Release\MilkFrog.exe`。
