<div align="center">

<img src="resources/main_body.png" alt="MilkFrog" width="160" />

# MilkFrog 奶蛙桌宠

**一只蹲在 Windows 桌面上的 Q 弹解压奶蛙，点它就变扁回弹，不吃内存，闲着时候几乎不占 CPU。**

<p>
  <img src="https://img.shields.io/badge/.NET%20Framework-4.6.2-512BD4?style=flat-square&logo=dotnet" alt=".NET Framework 4.6.2" />
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6?style=flat-square&logo=windows" alt="Windows" />
  <img src="https://img.shields.io/badge/Dependencies-Zero-2EA44F?style=flat-square" alt="Zero Dependencies" />
  <img src="https://img.shields.io/badge/Idle%20CPU-0%25-FF9800?style=flat-square" alt="Idle CPU 0%" />
</p>

</div>

---

## 这是个啥？

这是一个用原生 WinForms（.NET Framework 4.6.2）手搓出来的轻量小桌宠，没塞任何臃肿的框架和第三方库，把图片和音效全都直接打包进了一个单文件 `MilkFrog.exe` 里。

平时它就安安静静蹲在屏幕角落，不抢你打字和打游戏的焦点；你闲着没事戳它一下，它就跟果冻似的压成一张青蛙饼再弹回来。

---

## 它能干嘛？

- **果冻压扁回弹**：点一下就压扁再晃悠着弹回来，戳左边往左歪、戳右边往右歪；狂点的时候会直接打断上一次回弹，越戳越扁。自带 4 档回弹手感可以切（清脆快弹 / 标准果冻 / 软糯慢弹 / 超Q久晃）。
- **多种打击音效**：
  - **呱**（默认）：正宗青蛙叫。
  - **木鱼**：点一下敲一声木鱼，蛙头顶还会往上飘金色的 **`功德 +1`**。
  - **铃声 / 顺序铃声 (1~10)**：单音铃声，或者按顺序连敲 10 个音循环。
  - **我真没胖**：点一下一句，两句交替着来，连点自动打断不串音。
  - **嗷**：短促一嗓子。
- **长按大笑**：按住青蛙 1 秒不放（鼠标和 Windows 触控屏都好使，专门屏蔽了触屏长按弹右键的毛病），它会直接开始放完整的大笑 GIF 和笑声，播完自己恢复原样，期间点它也不会打断。
- **钢琴模式（8 只一组）**：托盘里一键召唤 8 只排成一排的奶蛙，头顶标着 `Do Re Mi Fa Sol La Si Do↑`，每只对应一个音，支持快速连弹和触控屏多指和弦。
- **无限“加一”**：嫌一只太孤单，托盘里点 **加一** 或者 **在正中间加一** 就能一直往屏幕上放新蛙；所有蛙共用同一份原图和音频线程，多开几只也不怎么涨内存。想干掉哪只，直接右键那只蛙点 **关闭此只** 就行。
- **全靠托盘管，桌面干净**：除了右键单只蛙关掉它之外，所有设置（音效、大小、手感、置顶、静音、加一、钢琴模式、关于、退出）全收在右下角系统托盘图标里。

---

## 怎么用？

1. 直接运行编译好的 `MilkFrog.exe`（在 Release 里下载，或者自己下面一步编译）。
2. **左键 / 手指轻点**：戳扁它并播放音效。
3. **按住拖动**：把青蛙拖到屏幕任意位置，松手还有落地震颤。
4. **按住 1 秒不动**：触发大笑动画和音频。
5. **右键单只青蛙**：关闭这一只（钢琴模式下是关闭整组）。
6. **右键右下角系统托盘青蛙图标**：切换音效、大小、手感、开钢琴模式、加一、看关于或者退出。

---

## 自己编译

不需要装 Visual Studio 也能编，Windows 10/11 自带的 .NET Framework `MSBuild.exe` 就能直接出成品：

```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe" .\MilkFrog.csproj /p:Configuration=Release /t:Rebuild
```

编译完直接去 `bin\Release\MilkFrog.exe` 拿单文件就行。

---

## 目录结构

```text
milk-frog/
├── Program.cs             # 入口
├── PetAppContext.cs       # 托盘菜单、多蛙管理、钢琴组与共享资源
├── PetForm.cs             # 透明分层窗体、渲染、触控/鼠标交互、功德飘字
├── JellySpring.cs         # 果冻压扁回弹的弹簧物理和手感预设
├── GifAnimation.cs        # 流式 GIF 播放与自动裁切空白边距
├── SoundEffectPlayer.cs   # 独立后台线程多音轨播放器（支持复音和打断）
├── AboutForm.cs           # 仿 X 风格的个人主页“关于”窗口
├── ResourceLoader.cs      # 内嵌资源加载（支持同名外部文件优先覆盖）
├── NativeMethods.cs       # Win32 P/Invoke（分层窗口、触控消息、音频）
├── MilkFrog.csproj        # .NET Framework 4.6.2 项目文件
├── App.config / app.manifest
└── resources/             # 图片、图标、GIF 和全部音效素材
```

