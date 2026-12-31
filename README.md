# 猫窝 · 工具箱 v1.1.1

一个自用的 Windows 桌面小工具集，C# / WPF 编写，单个 exe，基于系统自带的 .NET Framework 4.x，不需要 Python 或额外运行时。

包含**连点器**、**宏录制**、**工具箱**（Geek / 7-Zip 快捷启动、截图、音频解密）、**二次元图片**（在线图源、全屏看图、保存图片）、**外观**（壁纸、透明度、亮度、模糊、图标）五个页面。

## 功能一览

### 连点
- 前台 SendInput 点击，或后台 PostMessage 向指定窗口发送点击（不移动鼠标）
- 「全部启用」：目标窗口在前台时走 SendInput，不在前台时自动走 PostMessage，每次只点击一次
- 自定义点击间隔、随机间隔、随机偏移、按下-抬起时长、点击次数上限
- 固定坐标点击，或跟随当前光标
- 全局热键（默认 F9 开始/停止），支持鼠标 X1 / X2 侧键
- 独立急停键（默认 F10，可自定义，支持 Ctrl / Alt / Shift 组合），按下立即停止连点、宏回放和录制
- 安全阀：鼠标一移动就暂停（8px 阈值）、仅目标窗口在前台时点击
- 开始 / 停止提示音可自定义，支持 WAV 与 MP3，选择后复制到 `data\sounds`，未设置或解码失败时回退默认短音

### 宏录制
- 录制鼠标移动、点击、滚轮与键盘操作
- 倍速回放、循环次数、保存 / 读取 / 删除

### 工具箱
- 随包内置 Geek Uninstaller 1.6.0.200 与 7-Zip 26.05 ZS，也可手动指定外部版本
- 区域截图 / 全屏截图，保存到 `图片\猫窝截图`
- 安装版会创建「猫窝 7-Zip」轻量右键菜单，不注册系统级 DLL
- **音频解密**：工具箱「快捷入口」里的「音频解密」按钮，点开是猫窝自带的原生解密窗口（WPF，风格与主界面一致）
  - 支持网易云 `ncm/uc`、QQ 音乐 `qmc/mflac/mgg/tkm/cache`、酷狗 `kgm/kgma/vpr`、酷我 `kwm`、虾米 `xm`、咪咕 `mg3d`、汽水音乐 CENC `m4a/mp4`
  - 添加文件 / 添加文件夹 → 选输出目录 → 开始解密；逐文件显示「成功 → 产物 / 跳过：已存在 / 失败原因」，可中途停止，关闭窗口时若在解密会先确认
  - 重复点「音频解密」只会打开一个窗口
  - 已随包内置**精简版** Python 3.8.10 运行时，不需要另外装 Python：`tools\musicdec\runtime\python`（x64，约 10.1 MB）给 64 位进程用，`runtime\python32`（x86，约 9.9 MB）给 32 位进程用
  - 选 3.8.10 是因为它是官方最后一个支持 Windows 7 的版本（3.9+ 要求 Win8.1+）；两套运行时里都已放入微软签名的 UCRT（`ucrtbase.dll` + `api-ms-win-crt-*.dll`）做应用本地部署，Win7 不用另装 KB2999226；去掉了 tkinter / tcl-tk / ssl / sqlite / bz2 / lzma 等窗口用不到的模块
  - 窗口本身只起 `python.exe -s -u music_unlock.py`，所以不再依赖 tkinter；按猫窝进程位数自动挑 x64 或 x86 运行时，32 位 Windows 7 也能解密
  - 若内置 Python 起不来（例如 Win7 没打 KB2533623），窗口会在该文件状态里直接给出原因，而不是只显示一个退出码
  - 转码成 mp3 / flac / m4a 等需要 `ffmpeg.exe`，把它放进 `tools\musicdec` 即可；只解密不转码不需要 ffmpeg
  - 也可在 `data\settings.json` 的 `DecryptDir` 指向你自己那份完整的「音乐解密工具」目录

### 图片
- 在线随机获取二次元插画，点「换一张」自由更换
- 内置图源：赫萝（横屏 1080P）、P站速览（竖图、较快）
- 可手动添加自定义图源网址（直接返回 JPG / PNG 的地址，Referer 可留空），保存在本地
- 全屏看图（Esc 或单击退出）、保存当前图片到 `图片\猫窝图片`
- 页面只展示图片，不显示角色名、作品名或角色资料

### 外观
- 更换界面壁纸、设置桌面壁纸
- 调整整页透明度、亮度、模糊、玻璃强度
- 一键自定义窗口 / 托盘 / 快捷方式图标，支持恢复默认

### 其他
- 点 × 缩到托盘而不是退出
- 单实例：重复点快捷方式只会把托盘里的窗口叫回来，不会多开
- 程序目录内有独立 `uninstall.exe`，卸载时清理右键菜单、快捷方式和卸载登记

## 目录结构

```
catnest-toolbox/
├─ src/                    源码（可直接用 build.ps1 编译）
│  ├─ *.cs                 主程序源码
│  ├─ app.manifest         清单
│  ├─ build.ps1            编译脚本（主程序 + 安装器 + 便携包）
│  ├─ assets/              图标、默认壁纸
│  ├─ installer_src/       安装器源码
│  ├─ tests/               冒烟 / 集成测试源码
│  ├─ standalone/          独立版「音乐解密工具」的启动器源码与打包脚本
│  └─ tools/               随包内置的 Geek、7-Zip 与音乐解密工具
│     └─ musicdec/runtime/ 精简版 Python 3.8.10 运行时（python=x64 约 10.1 MB，python32=x86 约 9.9 MB，体积大，未纳入 git）
└─ release/                已编译好的发布包
   ├─ 猫窝_安装_v1.1.1.exe
   ├─ 猫窝_便携版.zip
   └─ 使用说明.txt
```

## 编译

需要 Windows + .NET Framework 4.x 自带的编译器（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`），不需要安装 Visual Studio。

```powershell
cd src
.\build.ps1 -OutputDir D:\jieasuo\012
```

脚本会编译 `src` 下全部 `*.cs` 为 `猫窝.exe`，再打包安装器、便携目录和便携 ZIP，输出到 `-OutputDir` 指定的目录。

## 运行

- 安装版：双击 `release\猫窝_安装_v1.1.1.exe`，默认装到 D:\maowo（无 D 盘时用 AppData\Local\maowo），不需要管理员权限；安装器会先做系统体检（Win7 需 SP1 + KB2533623），再退出目标目录内正在运行的猫窝/7-Zip，逐文件校验写入，支持 --silent 静默安装（环境不满足时返回码 2，安装失败 1）
- 便携版：解压 `release\猫窝_便携版.zip` 后运行 `猫窝.exe`，需连同 `assets`、`tools` 一起保留

## 数据位置

| 内容 | 路径 |
| --- | --- |
| 设置、宏、自定义壁纸和图标 | 程序目录 `data\` |
| 自定义提示音 | 程序目录 `data\sounds\` |
| 截图 | `图片\猫窝截图` |
| 保存的随机图片 | `图片\猫窝图片` |

## 兼容性

- AnyCPU，目标 Windows 7 SP1 / 8 / 8.1 / 10 / 11 的 32 位与 64 位系统；Windows 11 x64 已实测
- 依赖系统 .NET Framework 4.x（Win7 需先装 .NET Framework 4.x）；Win7 另需 Service Pack 1 与补丁 KB2533623，安装器会自动检测并在缺失时给出中文提示
- 音频解密运行时为 Python 3.8.10（官方最后支持 Win7 的版本），x64/x86 各一份，自带微软签名 UCRT 与 vcruntime；导入表只用到 Win7 自带的系统 DLL。已在本机 Win11 上用 16 个真实加密样本对拍 3.12 旧运行时：x64 / x86 输出逐一 MD5 一致，转码（ffmpeg）也一致
- Win7 实机尚未实测（没有 Win7 机器），首次在 Win7 上使用请先跑一个样本确认
- 内置 7-Zip 为 x64 版（与音频解密无关）；32 位 Win7 上 7-Zip 快捷入口不可用，可在工具箱里手动指定 x86 版 7zFM.exe
- 随机美图依赖第三方公共图源，图源失效时可在图片页切换或自行添加

## 说明

纯个人发癫创作，**禁止商用、禁止倒卖**。按现状提供，不对第三方图源可用性、内置 Geek / 7-Zip 的授权与适用性作任何担保。内置的 7-Zip 遵循其自身 License（见 `src\tools\7z\License.txt`），Geek Uninstaller 版权归原作者所有。

`src\tools\musicdec` 内的「音乐解密工具」（`music_unlock.py`）为第三方开源工具，版权归原作者所有，此处仅作本地整合使用；带 tkinter 界面的 `music_unlock_gui.py` 只放在独立免安装版里（源码见 `src\standalone`），猫窝内置版不收录。`src\tools\musicdec\runtime`（精简版 Python 3.8.10 运行时，x64 + x86 合计约 20 MB）体积过大未提交到仓库，自行编译时从 Release 的免安装包拷入即可，缺失时「音频解密」按钮会提示选择工具目录。运行时来源：python.org 官方 `python-3.8.10-embed-amd64.zip` / `embed-win32.zip`，UCRT 取自官方 3.8.10 安装器的 ucrt 组件（微软签名），详见 `src\standalone\build_standalone.ps1` 的拼装流程。
