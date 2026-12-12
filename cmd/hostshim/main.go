package main

import (
	"bufio"
	"bytes"
	"context"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"os"
	"os/signal"
	"path/filepath"
	"strings"
	"syscall"
	"time"
)

type execReq struct {
	Cmd      string            `json:"cmd"`
	Args     []string          `json:"args"`
	Cwd      string            `json:"cwd"`
	Env      map[string]string `json:"env,omitempty"`
	StdinB64 string            `json:"stdin_b64,omitempty"`
}

type streamEvent struct {
	Stream   string `json:"stream,omitempty"`
	Data     string `json:"data,omitempty"`
	ExitCode *int   `json:"exit_code,omitempty"`
	Error    string `json:"error,omitempty"`
}

func collectForwardedEnv() map[string]string {
	prefixes := []string{
		"CARGO_", "RUST", "BEVY_", "NEXTEST_", "WGPU_", "RAYON_",
		"PYTHON", "PIP_", "UV_", "NODE_", "NPM_", "PLAYWRIGHT_", "HOMEBREW_",
	}
	exact := map[string]bool{"NO_COLOR": true, "TERM": true, "CI": true, "COLORTERM": true, "TMPDIR": true}
	out := make(map[string]string)
	for _, kv := range os.Environ() {
		k, v, ok := strings.Cut(kv, "=")
		if !ok {
			continue
		}
		if exact[k] {
			out[k] = v
			continue
		}
		for _, p := range prefixes {
			if strings.HasPrefix(k, p) {
				out[k] = v
				break
			}
		}
	}
	return out
}

const maxStdinBytes = 16 << 20 // 16 MiB

// gitMayReadStdin reports whether a git invocation might legitimately consume stdin.
func gitMayReadStdin(args []string) bool {
	stdinSubcmds := map[string]bool{
		"apply": true, "am": true, "hash-object": true, "update-ref": true,
		"check-ignore": true, "check-attr": true, "cat-file": true,
		"fast-import": true, "unpack-objects": true, "stripspace": true,
		"mailinfo": true, "patch-id": true, "credential": true,
		"mktree": true, "commit-tree": true, "update-index": true,
	}
	for i := 0; i < len(args); i++ {
		a := args[i]
		if a == "--stdin" || a == "--file=-" || a == "-F-" {
			return true
		}
		if (a == "-F" || a == "--file") && i+1 < len(args) && args[i+1] == "-" {
			return true
		}
		if stdinSubcmds[a] {
			return true
		}
	}
	return false
}

func readPipedStdin(cmdName string, args []string) (string, error) {
	fi, err := os.Stdin.Stat()
	if err != nil {
		return "", nil
	}
	mode := fi.Mode()
	// Interactive TTY or /dev/null -> never read stdin.
	if (mode & os.ModeCharDevice) != 0 {
		return "", nil
	}
	// Regular file (e.g. heredoc / redirected file) -> read immediately without blocking.
	if mode.IsRegular() {
		data, err := io.ReadAll(io.LimitReader(os.Stdin, maxStdinBytes+1))
		if err != nil || len(data) == 0 {
			return "", err
		}
		if len(data) > maxStdinBytes {
			return "", fmt.Errorf("管道 stdin 超过 16 MB 上限，请改为写入 /tmp/edualc 临时文件后传入")
		}
		return base64.StdEncoding.EncodeToString(data), nil
	}
	// Claude Desktop / Node often spawns git metadata queries with an open, never-closed stdin pipe.
	if cmdName == "git" && !gitMayReadStdin(args) {
		return "", nil
	}
	// For pipes/sockets, wait briefly for the first chunk so an unclosed idle pipe never deadlocks the command.
	type firstRead struct {
		buf []byte
		err error
	}
	ch := make(chan firstRead, 1)
	go func() {
		b := make([]byte, 4096)
		n, rerr := os.Stdin.Read(b)
		ch <- firstRead{buf: b[:n], err: rerr}
	}()
	var initial []byte
	select {
	case res := <-ch:
		if res.err == io.EOF && len(res.buf) == 0 {
			return "", nil
		}
		if res.err != nil && res.err != io.EOF {
			return "", res.err
		}
		initial = res.buf
		if res.err == io.EOF {
			if len(initial) == 0 {
				return "", nil
			}
			return base64.StdEncoding.EncodeToString(initial), nil
		}
	case <-time.After(200 * time.Millisecond):
		// Idle open pipe with no incoming data -> proceed immediately without blocking.
		return "", nil
	}
	rest, err := io.ReadAll(io.LimitReader(os.Stdin, int64(maxStdinBytes+1-len(initial))))
	if err != nil {
		return "", err
	}
	data := append(initial, rest...)
	if len(data) > maxStdinBytes {
		return "", fmt.Errorf("管道 stdin 超过 16 MB 上限，请改为写入 /tmp/edualc 临时文件后传入")
	}
	if len(data) == 0 {
		return "", nil
	}
	return base64.StdEncoding.EncodeToString(data), nil
}

func main() {
	cmdName := filepath.Base(os.Args[0])
	args := os.Args[1:]
	if cmdName == "hostshim" {
		if len(args) == 0 {
			fmt.Fprintln(os.Stderr, "usage: hostshim <cmd> [args...]")
			os.Exit(2)
		}
		cmdName = args[0]
		args = args[1:]
	}

	cwd, _ := os.Getwd()
	endpoint := strings.TrimSpace(os.Getenv("HOSTEXEC_URL"))
	if endpoint == "" {
		endpoint = "http://gateway:18082/exec"
	}
	token := strings.TrimSpace(os.Getenv("HOSTEXEC_TOKEN"))
	if token == "" {
		token = strings.TrimSpace(os.Getenv("INTERNAL_TOKEN"))
	}

	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()

	stdinB64, stdinErr := readPipedStdin(cmdName, args)
	if stdinErr != nil {
		fmt.Fprintf(os.Stderr, "[hostshim] %v\n", stdinErr)
		os.Exit(1)
	}
	body, _ := json.Marshal(execReq{
		Cmd:      cmdName,
		Args:     args,
		Cwd:      cwd,
		Env:      collectForwardedEnv(),
		StdinB64: stdinB64,
	})
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, endpoint, bytes.NewReader(body))
	if err != nil {
		fmt.Fprintf(os.Stderr, "[hostshim] request error: %v\n", err)
		os.Exit(1)
	}
	req.Header.Set("Content-Type", "application/json")
	if token != "" {
		req.Header.Set("X-HostExec-Token", token)
	}

	client := &http.Client{
		Transport: &http.Transport{Proxy: nil},
	}
	resp, err := client.Do(req)
	if err != nil {
		if ctx.Err() != nil {
			os.Exit(130)
		}
		fmt.Fprintf(os.Stderr, "[hostshim] 无法连接宿主机命令守护进程 (%s): %v\n请确认宿主机已启动 scripts/hostexec.sh (或 start.sh)\n", endpoint, err)
		os.Exit(127)
	}
	defer resp.Body.Close()

	if resp.StatusCode != http.StatusOK {
		msg, _ := io.ReadAll(io.LimitReader(resp.Body, 4096))
		fmt.Fprintf(os.Stderr, "[hostshim] 宿主机拒绝执行 (HTTP %d): %s\n", resp.StatusCode, strings.TrimSpace(string(msg)))
		os.Exit(1)
	}

	scanner := bufio.NewScanner(resp.Body)
	scanner.Buffer(make([]byte, 64*1024), 4*1024*1024)
	exitCode := 0
	for scanner.Scan() {
		line := strings.TrimSpace(scanner.Text())
		if line == "" {
			continue
		}
		var ev streamEvent
		if json.Unmarshal([]byte(line), &ev) != nil {
			continue
		}
		switch ev.Stream {
		case "stdout":
			_, _ = io.WriteString(os.Stdout, ev.Data)
		case "stderr":
			_, _ = io.WriteString(os.Stderr, ev.Data)
		}
		if ev.Error != "" {
			fmt.Fprintf(os.Stderr, "[hostshim] %s\n", ev.Error)
		}
		if ev.ExitCode != nil {
			exitCode = *ev.ExitCode
		}
	}
	if err := scanner.Err(); err != nil {
		if ctx.Err() != nil {
			os.Exit(130)
		}
		fmt.Fprintf(os.Stderr, "[hostshim] stream error: %v\n", err)
		os.Exit(1)
	}
	os.Exit(exitCode)
}
