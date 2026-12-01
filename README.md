# 一帧截图 · FrameCut

一帧截图可以截取屏幕的一部分、用画笔标注，再把图片钉在屏幕上对照。Windows 版用快捷键截图，Android 版用悬浮按钮截图。两端都支持复制、保存和查看本机截图历史。

## 下载和使用

已发布的 **v1.0.0** 包含 Windows 和 Android 两端。本分支的 Windows 源码为 **1.1.0**，可按下文在本地构建。Android 为 **1.0.0**。

| 平台 | 下载 | 第一次截图 |
| --- | --- | --- |
| Windows 10 / 11（.NET Framework 4.8） | `FrameCut.exe` | 双击运行，按 F1，拖出选区。可以在设置中更换快捷键。 |
| Android 10 及以上 | `FrameCut-1.0.0.apk` | 安装后打开应用，按系统提示授予权限，启用「悬浮截图」，点悬浮按钮并拖出选区。 |

「保存」会写入系统图片目录和应用历史。「复制」会写入剪贴板并保留一份应用历史。历史默认保留 100 张，可在设置中调整。具体操作见 [Windows 使用说明](Windows/使用说明.txt) 和 [Android 使用说明](Android/使用说明.txt)。

## 从源码构建

在 Windows 上打开 PowerShell，进入仓库根目录。

**Windows** 需要 .NET Framework 4.8 及系统自带的 WinRT 元数据。运行以下命令，生成 `Windows/dist/FrameCut.exe`。

```powershell
.\Windows\build.ps1
```

**Android** 需要 JDK 17、Android SDK Platform 35 和 Build Tools 35.0.0。设置 `JAVA_HOME` 和 `ANDROID_HOME` 后运行以下命令，生成 `Android/dist/FrameCut-1.0.0.apk`。

```powershell
.\Android\build.ps1
```

首次 Android 构建会在本机生成应用签名。给已有安装发布更新时，需保留同一签名并递增清单中的 `versionCode`。可用 `-SigningDirectory` 指定签名目录。

## 许可证

本项目使用 [MIT 许可证](LICENSE)。
