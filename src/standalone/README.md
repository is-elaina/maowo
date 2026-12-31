# 音乐解密工具 —— 主流音乐平台加密文件解密工具

单文件、零第三方依赖的 Python 工具（只用标准库）。把各大音乐客户端下载的加密音频还原成标准音频文件（MP3 / FLAC / OGG / M4A / WAV / APE / WMA 等），解密后可直接用任意播放器播放。

支持平台：**网易云音乐、QQ 音乐、酷狗音乐、酷我音乐、虾米音乐、咪咕音乐、汽水音乐**。

> **Windows 免安装版（v1.1.1-win7，2026-12）目录说明**
>
> ```
> 音乐解密工具.exe         ← 启动器（Go 1.20 编译，仅导入 kernel32，Win7 兼容；先做运行时自检再启动界面）
> 启动音乐解密工具.bat     ← 备用的备用：exe 被拦截时改双击它（直接调 runtime\python\pythonw.exe）
> music_unlock_gui.py      ← 图形界面版（tkinter）
> music_unlock.py          ← 命令行版 / 核心
> runtime\python\          ← Python 3.8.10 运行时（64 位包为 x64，另有 32 位包为 x86）
>                             · 3.8.10 是官方最后支持 Windows 7 的版本
>                             · 已内置微软签名 UCRT（ucrtbase.dll + api-ms-win-crt-*.dll）与 vcruntime140
>                             · 含 tkinter / tcl-tk（8.6），已裁掉 idlelib、tcl 演示与测试等
> README.md / 使用说明.txt
> ```
>
> - 系统要求：Windows 7 SP1 + 补丁 KB2533623，或 Windows 8 / 8.1 / 10 / 11（32/64 位对应各自的包）。
> - 自检：`音乐解密工具.exe --check` 返回码 0 表示内置运行时（python38.dll + tkinter）自检通过。
> - 为减体积不再内置 ffmpeg.exe（原包 61 MB）；需要转码时把 ffmpeg.exe 放到本目录即可。
> - 启动器源码与打包脚本在仓库 `src\standalone\`（`launcher\main.go`、`build_standalone.ps1`）。

```
music_unlock_gui.py      ← 图形界面版（双击即用，已内置全部解密核心，完整源码）
music_unlock.py          ← 命令行版 / 核心库（完整源码，约 1660 行）
启动音乐解密工具.bat     ← Windows 双击启动图形界面（需要已装 Python 3.8+）
打包exe.bat              ← 可选：在 Windows 上用 PyInstaller 打成单个 exe
界面预览.png             ← 图形界面截图
测试报告.md              ← 真实音乐多文件测试报告（40 个样本 + 交叉验证 + bad.ncm 重做说明）
测试脚本/                ← 测试报告对应的生成/校验脚本与样本清单（打包在源码 zip 里）
README.md                ← 本说明
```

---

## 一、两种用法

### 方式 A：图形界面（推荐，点点鼠标就行）

1. 电脑上已安装 Python 3.8 或更高版本（Windows 安装时勾选 “Add Python to PATH”）。
2. **Windows**：双击 `启动音乐解密工具.bat`；macOS / Linux：在终端执行 `python3 music_unlock_gui.py`。
3. 点“＋ 添加文件”或“＋ 添加文件夹” → 按需改选项 → 点“▶ 开始解密”。

界面里能做的事：

- 文件列表逐行显示 **文件名 / 平台·类型 / 状态**（成功、跳过、失败原因，带颜色区分），下方日志区记录处理详情，进度条 + 计数实时更新；
- “输出目录”可留空（默认输出到每个源文件旁边），也可以点“浏览…”指定；
- 勾选项：递归子文件夹、覆盖已存在的文件、按“歌名 - 歌手”重命名（网易云 NCM）、把歌名/封面写入文件（网易云 NCM，需 mutagen）；
- 汽水音乐：在“PlayAuth”或“密钥（32 位 hex）”栏填一个即可解密 CENC 加密音频；
- 解密完成后点“打开输出目录”直接查看结果；解密过程中可随时点“停止”。

![界面预览](界面预览.png)

> 想生成不依赖 Python 的单个 exe：在 Windows 上双击 `打包exe.bat`（自动安装 PyInstaller 并打包），或手动执行
> `python -m PyInstaller --onefile --windowed --name 音乐解密工具 music_unlock_gui.py`，成品在 `dist\音乐解密工具.exe`。

### 方式 B：命令行（适合批量、脚本、服务器）

只需要系统里有 Python 3.8 或更高版本，无需 `pip install` 任何东西：

```bash
# 1. 解密单个文件（输出到歌曲所在目录，后缀自动换成真实格式）
python3 music_unlock.py 晴天.ncm

# 2. 批量解密整个文件夹（非递归）
python3 music_unlock.py 下载目录/

# 3. 递归处理子目录，结果统一放到 out 目录
python3 music_unlock.py -r -o out 下载目录/

# 4. 覆盖已有文件；按歌曲信息重命名为“歌名 - 歌手.后缀”
python3 music_unlock.py --overwrite --rename 晴天.ncm

# 5. 汽水音乐：CENC 加密音频 + PlayAuth（或直接给 32 位十六进制密钥）
python3 music_unlock.py --playauth 'l7wZ8lGF…（PlayAuth 字符串）' 加密缓存.m4a
python3 music_unlock.py --soda-key 00112233445566778899aabbccddeeff 加密缓存.m4a

# 6. 查看全部支持格式
python3 music_unlock.py --list-formats
```

Windows 上把 `python3` 换成 `py` 或 `python` 即可，例如 `py music_unlock.py 晴天.ncm`。

---

## 二、支持格式一览

| 平台 | 扩展名 | 输出格式 | 说明 |
| --- | --- | --- | --- |
| 网易云音乐 | `.ncm` | mp3 / flac（按文件头识别） | 读取内嵌歌名/歌手/专辑/封面；装了 mutagen 会自动写入标签与封面，`--no-tag` 可关闭 |
| 网易云音乐 | `.uc` | 按内容识别 | 缓存文件（整文件 XOR 0xA3） |
| QQ 音乐 | `.qmc0` `.qmc2` `.qmc3` `.qmcflac` `.qmcogg` `.qmcra` `.tkm` `.bkcmp3` `.bkcflac` `.bkcm4a` `.bkcwav` `.bkcape` `.bkcogg` `.bkcwma` 等 | 按内容识别（静态掩码输出 mp3/ogg/flac 等） | QMCv1 静态掩码 |
| QQ 音乐 | `.mflac` `.mflac0` `.mflac1` `.mflach` `.mgg` `.mgg0` `.mgg1` `.mggl` `.mmp4` `.qmc4` `.qmc6` `.qmc8` `.qmcflac` `.qmcogg` | flac / ogg / m4a | QMCv2：Map 密码、RC4 密码、QTag 尾部密钥、EncV2 混淆密钥均已支持 |
| QQ 音乐 | `.tm0` `.tm2` `.tm3` `.tm6` | mp3 / m4a | TM 系列（tm0/tm3 原样输出，tm2/tm6 修复 ftyp 头后输出 m4a） |
| QQ 音乐 | `.cache` | 按内容识别 | 缓存文件（XOR 0xF4 + 循环左移 2 位） |
| 酷狗音乐 | `.kgm` `.kgma` | 按内容识别（通常 mp3/flac） | KGM v3，三种表驱动的掩码算法 |
| 酷狗音乐 | `.vpr` | 按内容识别 | VPR（KGM 掩码 + 17 字节差分掩码） |
| 酷我音乐 | `.kwm` | 按内容识别（通常 mp3/flac） | 文件头 `yeelion-kuwo`，32 字节周期掩码 |
| 虾米音乐 | `.xm` | wav / flac / mp3 / m4a（看文件头声明） | 文件头 `ifmt`，dataOffset 之后逐字节变换 |
| 咪咕音乐 | `.mg3d` | wav | 加密 WAV：自动在文件头中寻找 32 字节十六进制密钥 |
| 汽水音乐 | CENC 加密的 MP4 / M4A（如电脑版 `LunaCacheV2` 缓存、`*.bin`） | m4a | 需 `--playauth` 或 `--soda-key`；AAC 与 FLAC-in-MP4 均可，容器内的 `enca` 会改回 `mp4a` / `fLaC` |

**自动识别**：程序先看文件头的魔数（`CTENFDAM`、KGM/VPR 头、`yeelion-kuwo`、`ifmt`、CENC 的 `enca`+`senc`），识别不出来时才按扩展名分派。所以改过扩展名、或者直接丢一个没有扩展名的文件进去，也能正确处理。

**普通音频自动跳过**：已经是 mp3 / flac / wav / m4a / ogg / aac / wma / ape / dff 的文件会被识别为“已是标准音频”并跳过，不会误删或改坏。

---

## 三、汽水音乐（CENC）特别说明

汽水音乐的音频是 **标准 CENC 加密的 MP4**（AES-128-CTR，`enca` 采样条目 + `senc` 每样本 IV），不是自定义流密码，所以除了加密文件本身，还必须提供 16 字节密钥：

1. **PlayAuth（推荐）**：`--playauth '<字符串>'`，程序按汽水音乐客户端的 `decodeSpade` 算法从 PlayAuth 推导出密钥（纯 Python 实现，已验证与官方 425 组缓存 PlayAuth→密钥 100% 一致）。
2. **直接给密钥**：`--soda-key <32 位十六进制>`，跳过第一层推导。

两者都不提供时，若检测到 CENC 加密文件会明确提示需要加这两个参数之一。

补充说明：

- 解密支持 **非分片** 与 **分片式（moof/mdat）** 两种 CENC 布局，AAC 曲目和 24-bit FLAC-in-MP4 无损曲目都支持（后者的输出仍为 MP4 容器，可用 `ffmpeg -i out.m4a -c copy out.flac` 提取成纯 FLAC）。
- 纯标准库下 AES-CTR 约 0.8 MB/s；如果环境里装有 `cryptography` 或 `pycryptodome`，程序会自动改用它们的 C 实现加速（几十 MB 的文件瞬间完成）。**不装也能用**。
- **暂不支持安卓版 `.mdl`**：那是汽水音乐 Android 客户端私有的分段缓存格式（还带 `.mdlNodeconf` 元数据文件），公开资料里没有离线解析方案、也需要 App 内的 PlayAuth 才能出密钥，因此本工具只对电脑版缓存/拿得到的 CENC 加密音频 + PlayAuth 生效。
- 本工具只做**本地文件解密**，不包含从汽水音乐服务器下载/抓取音频的功能。

---

## 四、命令行参数

```
python3 music_unlock.py [选项] <文件或目录>...

位置参数
  paths                 要解密的文件或目录（可一次给多个；目录默认只看当前层，加 -r 递归）

选项
  -o, --output DIR      输出目录（默认输出到源文件所在目录；目录不存在会自动创建）
  -r, --recursive       递归处理子目录
  --overwrite           目标文件已存在时覆盖（默认跳过）
  --rename              按歌曲信息重命名为“歌名 - 歌手.后缀”（目前仅网易云 NCM 内嵌了这类信息）
  --no-tag              不把网易云 NCM 内嵌的歌曲信息/封面写入解密后的文件
  --playauth STR        汽水音乐 PlayAuth 字符串，用于解密 CENC 加密音频
  --soda-key HEX        汽水音乐 16 字节 AES 密钥（32 位十六进制），与 --playauth 二选一
  -q, --quiet           安静模式：只输出失败信息和最终汇总
  -V, --version         显示版本号
  --list-formats        列出支持的文件格式
  -h, --help            帮助
```

**输出规则**

- 输出文件名 = 源文件名去掉扩展名 + 解密后识别出的真实扩展名。例如 `晴天.ncm` → `晴天.flac`，`abc.mflac` → `abc.flac`，`abc.qmc0` → `abc.mp3`。
- `--playauth` / `--soda-key` 生效时，目录扫描会额外把 `.m4a/.mp4/.bin` 纳入候选，方便直接扫汽水音乐的缓存目录。
- 输出先写 `<目标>.part` 再原子改名；中途失败不会留下半截文件。
- 逐文件输出 `[序号/总数] 成功/跳过/失败 …`，结束时汇总“成功 / 跳过 / 失败”数量与耗时。
- **退出码**：有任意文件失败时返回 `1`，否则 `0`（路径不存在、参数错误返回 `2`）。

---

## 五、标签与封面（可选）

网易云 `.ncm` 内嵌的元数据（歌名、歌手、专辑、封面）不需要任何第三方库就能解析出来，用于 `--rename` 或打印。

如果想把它**写进**解密后的 MP3 / FLAC 文件：

```bash
pip install mutagen
```

装了 mutagen 后程序会自动写入（MP3 用 ID3v2 的 TIT2/TPE1/TALB/APIC，FLAC 用 Vorbis Comment + PICTURE；封面按魔数区分 PNG/JPEG）。没装也不影响解密，只会提示一次“已跳过写入标签”。不想装也不想看提示，加 `--no-tag`；图形界面里对应“把歌名/封面写入文件”勾选框。

其他平台的加密格式本身不携带可读的歌曲标签（文件名是什么就输出什么），所以 `--rename` 对它们不起作用。

---

## 六、暂不支持 / 已知限制

| 格式 | 原因 |
| --- | --- |
| 酷狗 `.kgg`（2024 年后的新格式） | 密钥不在文件里，要从酷狗客户端密钥库（`kgmusic.db` / `mggkey_multi_process`）提取，属客户端取密钥，不在本工具范围 |
| 汽水音乐 Android `.mdl` | 客户端私有分段缓存，无公开离线格式说明，且同样依赖 App 内的 PlayAuth |
| QQ 音乐 STag（无内嵌密钥的新版） | 文件尾是 `STag`，里面没有密钥，无法离线解密；程序会明确提示（QTag 格式正常支持） |
| JOOX `.ofl_en` | 需要登录账号的 UUID，不只是文件本身 |
| 喜马拉雅 `.x2m/.x3m` | 按需求不包含（已移除） |

另外，所有平台都遵循一个前提：**文件本身要是完整的加密下载文件**。被播放器截断的试听片段、损坏的文件可能解不出来，程序会给出 `失败` 提示而不会输出坏文件。

---

## 七、算法简述（给想了解原理的人）

| 格式 | 核心原理 |
| --- | --- |
| NCM | 第 1 层：AES-128-ECB 解出 RC4-KSA 的流密钥（去掉 `neteasecloudmusic` 前缀）→ 256 字节 keybox；第 2 层：音频与 keybox 周期 XOR。元数据同样用 AES-128-ECB 解密后取 JSON |
| QMCv1/静态 | 固定 256 字节盒：`mask(i) = box[(i² + 27) & 0xff]`（`i > 0x7fff` 时对 `0x7fff` 取模）；密钥流前 `0x8000` 字节为 32767 周期 + 第 0x7fff 号单字节，其后循环使用“左移 1 字节”的周期流 |
| QMCv2/Map | 密钥经两层魔改 TEA（CBC 式链接 + 盐 + 7 字节零校验）还原；`idx=(i²+71214)%len(key)`，取 key[idx] 循环移位得掩码 |
| QMCv2/RC4 | 同上的密钥还原；标准 RC4-KSA 初始化 S 盒，按 128 字节首段 + 5120 字节分段生成密钥流，段内跳过 `hash/((seg+1)*key[seg])*100 % N` 个字节 |
| QMCv2/QTag | 文件尾部 `… key字节 … ,歌曲ID , 4字节大端密钥长度 , "QTag"`，密钥同样经 TEA 还原，长度 >300 用 RC4，否则 Map |
| QMC/EncV2 | 密钥字符串以 `QQMusic EncV2,Key:` 开头时：TEA(MIX_KEY1) → TEA(MIX_KEY2) → Base64 → 再走上述密钥推导 |
| TM | tm2/tm6 把前 8 字节恢复为 `00 00 00 20 'ftyp'` 即得 m4a；tm0/tm3 直接透传 |
| KGM / VPR | 17 字节 key；`mask(i) = MaskV2PreDef[i % 272] ^ F[i >> 4]`，`F[k] = T1[k%272] ^ T2[(k>>4)%272] ^ F[k>>8]`（k≥17，前 17 项为 0）；解密 `out = L(audio ^ key) ^ L(mask)`，其中 `L(x)=x^((x&0xf)<<4)`；VPR 末尾再 XOR 17 字节差分掩码 |
| KWM | 头 0x400 字节之后，用 `0x18..0x20` 的小端 u64 十进制字符串（补齐/截断到 32 位）与固定串 `MoOtOiTvINGwd2E6n0E1i7L5t2IoOoNk` 异或出 32 字节掩码循环 XOR |
| XM | `ifmt` 头记录类型、dataOffset、单字节 key；`i >= dataOffset` 的字节做 `((b - key) & 0xff) ^ 0xff` |
| MG3D | 在文件头 0x20..0x260 每 32 字节找全大写十六进制的候选密钥，满足 RIFF/WAVEfmt/块名校验后，整文件 `(b - key[i%32]) & 0xff` |
| 汽水 CENC | PlayAuth → `decodeSpade` 得 AES-128 密钥；按 `stsz/stco/stsc`（或 `moof/tfhd/trun`）定位每个 sample，用 `senc` 里的 8 字节 IV 做 AES-CTR（IV 占计数器高 8 字节），最后把 `enca` 改回 `mp4a` 或 `fLaC` |

实现上还做了这些优化，保证大文件也快：

- 周期密钥流（QMC/KWM/NCM 等）预生成后按 4MB 分块用 Python 大整数 XOR（C 级速度）；
- KGM 掩码的 `F` 序列用递推 + 256 张 256 字节 XOR 翻译表批量生成，`MaskV2PreDef` 用 `bytes.translate` 做半字节交换；
- 实测（纯标准库）：NCM 8MB ≈ 0.03s，KGM 8MB ≈ 0.10s，QMC 静态 8MB ≈ 0.05s，QMC RC4 8MB ≈ 1.1s。

---

## 八、验证情况

程序交付前跑过 52 项自动检查，全部通过，主要包括：

- **AES**：加密/解密块、ECB+去填充、CTR 纯 Python 实现与 `cryptography` 库逐字节一致。
- **QMC（官方 unlock-music 测试向量）**：4 组密钥推导（mflac_map / mgg_map / mflac0_rc4 / mflac_rc4）结果与 `*_key.bin` 完全一致；5 组真实密文（含 mflac0_rc4 长密钥、mflac_rc4、mflac_map、mgg_map、qmc0_static）各 65536 字节解密结果与 `*_target.bin` 完全一致。
- **KGM**：`F` 递推序列与官方 4 MB 掩码文件 `kgm.mask` 全量 4,194,304 字节零差异；KGM / VPR 合成样本加密→解密往返一致。
- **NCM**：按真实格式布局合成样本（含元数据、封面），解密音频、歌名/歌手/专辑/封面全部还原；损坏文件正确报错；`.uc` 缓存正常。
- **KWM（两种文件头）、XM、MG3D、TM0/2/3/6、`.cache`**：合成样本往返一致。
- **汽水音乐**：425 组真实 `PlayAuth → 密钥` 对照全部一致；用新版 ffmpeg 生成真实的 CENC 加密 AAC 文件（非分片、分片两种），本工具解密后 `ffprobe` 识别为 AAC、解码 PCM 的 MD5 与 ffmpeg 自身解密结果完全一致；FLAC-in-MP4 的 `fLaC` 修补通过合成样本验证；`--playauth` 与 `--soda-key` 两条 CLI 路径均验证通过。
- **CLI 端到端**：目录扫描（递归/非递归）、跳过已有、`--overwrite`、`--rename`、`--no-tag`、缺失路径退出码等 10 项。
- **标签写入**：装 mutagen 后用真实编码的 MP3/FLAC 加密成 NCM 再解密，ID3 与 FLAC 标签、PNG 封面写入正确，音频可正常解码。
- **真实音乐多文件测试（2026-12-20，详见 `测试报告.md`）**：用真实音乐（SoundHelix 示例 MP3、真实无损 FLAC，转出 mp3/flac/ogg/m4a/wav 五种编码）生成 40 个各平台加密样本（含 8.9 MB 完整 MP3、8 MB FLAC、重做后的合法 `bad.ncm`），命令行批量解密 **40/40 成功**、总耗时约 3.6 秒，输出与原音频逐字节一致、ffprobe 可正常识别；其中 17 个 NCM / QMCv2 / KGM / VPR / KWM 样本另用第三方库 `libtakiyasha` 独立解密比对，md5 **17/17 一致**；真实网易云文件 `ncmdump/test/test.ncm` 输出 155,727 字节、元数据“贝贝 / 李荣浩 / 耳朵”，与 ncmdump 仓库测试期望完全一致。
- **图形界面（music_unlock_gui.py）**：在虚拟显示器（Xvfb）里用 13 个真实样本（NCM×3 含重做的 `bad.ncm`、QMCv1、QMCv2、KGM、KGMA、VPR、KWM、XM、MG3D、TM2、汽水 CENC）自动跑完整流程：**13/13 成功**，输出与命令行版 md5 13/13 一致；再点一次全部“跳过”，0 失败；界面截图见 `界面预览.png`。

---

## 九、免责声明

本工具仅用于解密**你本人合法获取**的音乐文件（例如自己账号下载的歌曲），方便在本地设备上备份、离线播放。请勿用于传播、分享或商业使用受版权保护的内容；因使用本工具产生的一切后果由使用者自行承担。