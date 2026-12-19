# 一帧截图 · FrameCut

一帧截图可以框选屏幕区域、标注图片、把图片或文字贴在屏幕上，也可以录制视频和 GIF。Windows 版用快捷键截图，Android 版用悬浮按钮截图。两端都能在中转站查看截图历史、收藏文件和分享文字。

## 下载和使用

本分支为 **1.2.1**。两端的 GIF 录制与导出先比较原始像素，再为变化区域分配颜色，减少偏色、细节消失和背景闪烁。Android 的悬浮图标在旋转后重新贴边，切换深浅色时可继续录制。

下表指向已发布的 1.2 安装包。使用下方构建命令可生成本分支版本。

两端均支持在录制过程中移动和拉伸选区。输出分辨率由开录时的选区决定。更改宽高比时，画面等比缩放并补黑边。

| 平台 | 下载 | 第一次截图 |
| --- | --- | --- |
| Windows 10 / 11（.NET Framework 4.8） | [FrameCut-1.2.exe](https://github.com/MillerKing0702/FrameCut/releases/download/v1.2/FrameCut-1.2.exe) | 双击运行，按 F1，拖出选区。按 Esc 取消。可以在设置中更换快捷键。 |
| Android 10 及以上 | [FrameCut-1.2.apk](https://github.com/MillerKing0702/FrameCut/releases/download/v1.2/FrameCut-1.2.apk) | 安装后按提示授权并启用「悬浮截图」。默认点一次侧边图标打开中转站，再点一次图标截图。 |

**Android 智能避障**　默认关闭。需要时在首页「设置 → 权限与后台」打开开关，再点「一键申请」进入系统无障碍设置，选择「一帧截图 · 智能避障」并确认。授权允许访问窗口内容，模块仅根据控件位置与交互状态为悬浮图标让位，不读取文字、不代替点击、不联网。自绘控件可能无法识别。关闭开关即可停用，不影响普通截图和录制。

**Android 1.2.1 保存失败时**　已完成编码的文件保留在应用内。点首页「待保存」重试或另存到系统相册。设置中可清理没有收藏引用的导入副本。

**Android 1.2 已知问题**　如果自定义保存目录被移除、写入权限失效或存储空间不足，录制的视频或 GIF 可能无法保存，临时文件也会被清理。录制重要内容前，建议先确认剩余空间，使用默认目录或试录一小段并检查回放。

[查看全部历史版本](https://github.com/MillerKing0702/FrameCut/releases)。Windows 1.1 系列按构建时间依次为 1.1.0、1.1.1、1.1，其中 1.1 是该系列的最后一版。Android 从 1.0.0 直接更新到 1.2。

「保存」会写入系统图片目录和应用历史。「复制」会写入剪贴板并保留一份应用历史。历史默认保留 100 张，可在设置中调整。具体操作见 [Windows 使用说明](Windows/使用说明.txt) 和 [Android 使用说明](Android/使用说明.txt)。

## 从源码构建

在 Windows 上打开 PowerShell，进入仓库根目录。

**Windows** 需要 .NET Framework 4.8 及系统自带的 WinRT 元数据。运行以下命令，生成 `Windows/dist/FrameCut-1.2.1.exe`。

```powershell
.\Windows\build.ps1 -OutputExe .\Windows\dist\FrameCut-1.2.1.exe
```

**Android** 需要 JDK 17、Android SDK Platform 35 和 Build Tools 35.0.0。设置 `JAVA_HOME` 和 `ANDROID_HOME` 后运行以下命令，生成 `Android/dist/FrameCut-1.2.1.apk`。

```powershell
.\Android\build.ps1
```

首次 Android 构建会在本机生成应用签名。给已有安装发布更新时，需保留同一签名并递增清单中的 `versionCode`。可用 `-SigningDirectory` 指定签名目录。

## 许可证

本项目使用 [MIT 许可证](LICENSE)。
