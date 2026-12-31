// 音乐解密工具（独立版）启动器 —— Go 1.20 编译，纯 Win32 API，兼容 Windows 7 SP1 ~ Windows 11（x64 / x86 各编一份）
//
// 做三件事：
//   1. 找到同目录的 runtime\python\pythonw.exe 与 music_unlock_gui.py，缺哪个用中文弹窗说明；
//   2. 启动前先用 python.exe -I 做一次隐藏自检（import tkinter），把「DLL 缺失 / Win7 没打补丁」这类
//      静默闪退变成明确的提示框（0xC0000135 等 NTSTATUS 退出码）；
//   3. 隐藏窗口拉起 pythonw.exe music_unlock_gui.py，把命令行参数原样转发给它；异常退出时给出退出码提示。
//
// 附加参数：--check 只做运行时自检，不开窗口，退出码 0=通过，2=自检失败（供构建脚本/自动化测试用）。
package main

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"syscall"
	"time"
	"unsafe"
)

const (
	mbOK        = 0x00000000
	mbIconError = 0x00000010
	mbIconInfo  = 0x00000040
	mbTopmost   = 0x00001000
	createNoWin = 0x08000000
)

var (
	user32          = syscall.NewLazyDLL("user32.dll")
	procMessageBoxW = user32.NewProc("MessageBoxW")
)

func messageBox(title, text string, flags uintptr) {
	t, err1 := syscall.UTF16PtrFromString(title)
	m, err2 := syscall.UTF16PtrFromString(text)
	if err1 != nil || err2 != nil {
		return
	}
	procMessageBoxW.Call(0, uintptr(unsafe.Pointer(m)), uintptr(unsafe.Pointer(t)), flags|mbTopmost)
}

func exeDir() string {
	p, err := os.Executable()
	if err != nil {
		p = os.Args[0]
	}
	if abs, err := filepath.Abs(p); err == nil {
		p = abs
	}
	return filepath.Dir(p)
}

// 运行一个隐藏的控制台子进程，返回退出码（NTSTATUS 以 uint32 原样返回）
func runHidden(exe string, args []string, dir string, timeout time.Duration) (uint32, string) {
	cmd := exec.Command(exe, args...)
	cmd.Dir = dir
	cmd.SysProcAttr = &syscall.SysProcAttr{HideWindow: true, CreationFlags: createNoWin}
	out, err := cmd.CombinedOutput()
	if err == nil {
		return 0, string(out)
	}
	code := uint32(1)
	if ee, ok := err.(*exec.ExitError); ok {
		code = uint32(ee.ExitCode())
	} else {
		code = 0xFFFFFFFF // 连进程都没起来（极少见）
	}
	return code, string(out) + "\n" + err.Error()
}

func describeCode(code uint32) string {
	switch code {
	case 0xC0000135:
		return "缺少运行所需的系统 DLL（0xC0000135）"
	case 0xC000007B:
		return "程序位数或 DLL 不匹配（0xC000007B）"
	case 0xC0000142:
		return "DLL 初始化失败（0xC0000142）"
	case 0xC0000005:
		return "运行时访问冲突（0xC0000005）"
	}
	return fmt.Sprintf("退出码 0x%08X", code)
}

const win7Hint = "如果这是 Windows 7，请先确认：\r\n" +
	"  1. 系统已升级到 Windows 7 SP1（右键“计算机”→“属性”查看）；\r\n" +
	"  2. 已安装微软补丁 KB2533623（Python 3.8 运行库所需）；\r\n" +
	"  3. 压缩包已完整解压，runtime 文件夹没有被杀毒软件删除或隔离。\r\n" +
	"Windows 8 / 10 / 11 出现此提示，通常是杀毒软件隔离了 runtime 里的文件，请重新解压。"

func main() {
	dir := exeDir()
	pythonDir := filepath.Join(dir, "runtime", "python")
	pyConsole := filepath.Join(pythonDir, "python.exe")
	pyWindowed := filepath.Join(pythonDir, "pythonw.exe")
	script := filepath.Join(dir, "music_unlock_gui.py")

	checkOnly := false
	var forward []string
	for _, a := range os.Args[1:] {
		if a == "--check" {
			checkOnly = true
			continue
		}
		forward = append(forward, a)
	}

	if _, err := os.Stat(script); err != nil {
		if checkOnly {
			fmt.Println("missing: music_unlock_gui.py")
			os.Exit(2)
		}
		messageBox("音乐解密工具",
			"找不到 music_unlock_gui.py。\r\n请把整个压缩包完整解压到一个文件夹后再运行（不要只单独复制 exe）。",
			mbIconError)
		os.Exit(1)
	}
	if _, err := os.Stat(pyWindowed); err != nil {
		if checkOnly {
			fmt.Println("missing: runtime\\python\\pythonw.exe")
			os.Exit(2)
		}
		messageBox("音乐解密工具",
			"缺少内置的 Python 运行时（runtime\\python\\pythonw.exe 不存在）。\r\n"+
				"请重新解压完整的压缩包，并检查杀毒软件是否误删了 runtime 文件夹。",
			mbIconError)
		os.Exit(1)
	}

	// 启动前自检：用控制台版 python.exe 隐藏运行，确认 python38.dll / UCRT / tkinter / tcl-tk 都能加载
	if _, err := os.Stat(pyConsole); err == nil {
		code, detail := runHidden(pyConsole, []string{"-I", "-c", "import sys, tkinter, _tkinter"}, dir, 30*time.Second)
		if code != 0 {
			if checkOnly {
				fmt.Printf("probe failed: %s\n%s\n", describeCode(code), detail)
				os.Exit(2)
			}
			messageBox("音乐解密工具 · 无法启动",
				"内置的 Python 运行时自检没通过："+describeCode(code)+"\r\n\r\n"+win7Hint,
				mbIconError)
			os.Exit(2)
		}
	}

	// --check：自检通过就立即返回，不打开界面（退出码 0）
	if checkOnly {
		fmt.Println("ok")
		os.Exit(0)
	}

	// 用 -E -s：不吃外部 PYTHONPATH / PYTHONHOME，也不加载用户目录的 site-packages，
	// 但保留「脚本所在目录」在 sys.path 里（脚本若拆分模块也能导入）
	args := append([]string{"-E", "-s", script}, forward...)
	cmd := exec.Command(pyWindowed, args...)
	cmd.Dir = dir
	cmd.SysProcAttr = &syscall.SysProcAttr{HideWindow: true}
	err := cmd.Run()
	if err == nil {
		os.Exit(0)
	}
	code := uint32(1)
	if ee, ok := err.(*exec.ExitError); ok {
		code = uint32(ee.ExitCode())
		if code == 0 {
			os.Exit(0)
		}
	}
	if checkOnly {
		fmt.Printf("launch failed: %s\n", describeCode(code))
		os.Exit(2)
	}
	hint := ""
	if code == 0xC0000135 || code == 0xC000007B || code == 0xC0000142 || code == 0xFFFFFFFF {
		hint = "\r\n\r\n" + win7Hint
	} else if code == 1 {
		hint = "\r\n\r\n如界面一闪而过，可双击「启动音乐解密工具.bat」查看具体报错信息。"
	}
	messageBox("音乐解密工具",
		"程序异常退出："+describeCode(code)+hint,
		mbIconError)
	if code&0xFF == 0 {
		os.Exit(1)
	}
	os.Exit(int(code & 0xFF))
}