package main

import (
	"bufio"
	"bytes"
	"crypto/sha256"
	_ "embed"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"github.com/pkg/sftp"
	"golang.org/x/sys/windows"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"syscall"
	"unicode"
)

//go:embed mount.py
var mountScript string

type Share struct {
	Name   string
	Folder string
	Mode   string
}

func (s Share) key() string { return fmt.Sprintf("%x", sha256.Sum256([]byte(s.Name)))[:16] }
func (s Share) valid() bool {
	if len(s.Name) < 1 || len(s.Name) > 180 || strings.ContainsAny(s.Name[:1], " .-") || strings.HasSuffix(s.Name, ".") || strings.HasSuffix(s.Name, " ") {
		return false
	}
	for _, r := range s.Name {
		if !(unicode.IsLetter(r) || unicode.IsNumber(r) || strings.ContainsRune("_-. ()（）", r)) {
			return false
		}
	}
	return (s.Mode == "rw" || s.Mode == "ro" || s.Mode == "off") && len(s.Folder) > 3 && filepath.IsAbs(s.Folder) && len(filepath.VolumeName(s.Folder)) == 2 && filepath.Clean(s.Folder) == s.Folder
}
func (s Share) open() (*os.Root, error) {
	if !s.valid() {
		return nil, errors.New("INVALID")
	}
	p := s.Folder
	real, e := filepath.EvalSymlinks(p)
	if e != nil || !strings.EqualFold(real, p) {
		return nil, errors.New("SOURCE")
	}
	if info, e := os.Lstat(p); e != nil || !info.IsDir() || !regular(info) {
		return nil, errors.New("SOURCE")
	}
	root, e := os.OpenRoot(p)
	if e != nil {
		return nil, errors.New("SOURCE")
	}
	return root, nil
}
func controlDir() string               { e, _ := os.Executable(); return filepath.Dir(e) }
func dataDir() string                  { return filepath.Join(controlDir(), "mounts") }
func (s Share) file(ext string) string { return filepath.Join(dataDir(), s.key()+ext) }
func readShare(id string) (Share, error) {
	var s Share
	if len(id) != 16 {
		return s, errors.New("CONFIG")
	}
	if _, err := hex.DecodeString(id); err != nil {
		return s, errors.New("CONFIG")
	}
	p := filepath.Join(dataDir(), id+".json")
	data, e := os.ReadFile(p)
	if e != nil || json.Unmarshal(bytes.TrimPrefix(data, []byte{0xef, 0xbb, 0xbf}), &s) != nil || !s.valid() || s.key() != id {
		return s, errors.New("CONFIG")
	}
	return s, nil
}
func silent(program string, args ...string) *exec.Cmd {
	c := exec.Command(program, args...)
	c.SysProcAttr = &syscall.SysProcAttr{HideWindow: true, CreationFlags: windows.CREATE_NO_WINDOW}
	return c
}
func (s Share) remote(mode string) *exec.Cmd {
	cfg := filepath.Clean(filepath.Join(controlDir(), "..", "vm", "ssh_config"))
	ssh := filepath.Join(os.Getenv("SystemRoot"), "System32", "OpenSSH", "ssh.exe")
	code := strings.ReplaceAll(strings.ReplaceAll(mountScript, "\r\n", "\n"), "'", "'\"'\"'")
	remote := "sudo -n /usr/bin/python3 -I -B -c '" + code + "' " + mode + " " + hex.EncodeToString([]byte(s.Name))
	return silent(ssh, "-T", "-F", cfg, "-o", "StrictHostKeyChecking=yes", "-o", "BatchMode=yes", "-o", "ConnectTimeout=10", "-o", "ServerAliveInterval=10", "-o", "ServerAliveCountMax=3", "edualc-local", remote)
}

type pipes struct {
	io.Reader
	io.WriteCloser
}

func (p pipes) Close() error { return p.WriteCloser.Close() }
func (s Share) notice(value string) {
	path := s.file(".state")
	tmp := path + fmt.Sprintf(".%d", os.Getpid())
	if os.WriteFile(tmp, []byte(fmt.Sprintf("%d|%s", os.Getpid(), value)), 0600) == nil {
		_ = os.Rename(tmp, path)
	}
}
func (s Share) serve() error {
	if s.Mode != "rw" && s.Mode != "ro" {
		return errors.New("DISABLED")
	}
	root, err := s.open()
	if err != nil {
		return err
	}
	defer root.Close()
	if err = sftp.SetSFTPExtensions("posix-rename@openssh.com", "statvfs@openssh.com"); err != nil {
		return err
	}
	ssh := s.remote(s.Mode)
	rd, _ := ssh.StdoutPipe()
	wr, _ := ssh.StdinPipe()
	diag, _ := ssh.StderrPipe()
	if err = ssh.Start(); err != nil {
		return errors.New("SSH")
	}
	done := make(chan string, 1)
	go func() {
		reason := ""
		sc := bufio.NewScanner(diag)
		for sc.Scan() {
			v := sc.Text()
			switch {
			case strings.HasPrefix(v, "EDUALC:READY:"):
				s.notice(strings.TrimPrefix(v, "EDUALC:"))
			case strings.HasPrefix(v, "EDUALC:ERROR:"):
				reason = strings.TrimPrefix(v, "EDUALC:ERROR:")
			default:
				if len(v) > 160 {
					v = v[:160]
				}
				if strings.HasPrefix(v, "sshfs:") || strings.HasPrefix(v, "fuse:") || strings.HasPrefix(v, "ssh:") || strings.HasPrefix(v, "sudo:") {
					fmt.Fprintln(os.Stderr, v)
				}
			}
		}
		done <- reason
	}()
	h := &shareFS{root: root, readonly: s.Mode == "ro"}
	server := sftp.NewRequestServer(pipes{rd, wr}, sftp.Handlers{FileGet: h, FilePut: h, FileCmd: h, FileList: h}, sftp.WithRSAllocator())
	err = server.Serve()
	server.Close()
	reason := <-done
	result := ssh.Wait()
	if reason != "" {
		return errors.New(reason)
	}
	if result != nil || (err != nil && !errors.Is(err, io.EOF)) {
		return errors.New("SSH")
	}
	return nil
}
func resultError(data []byte) error {
	for _, l := range strings.Split(string(data), "\n") {
		if strings.HasPrefix(l, "EDUALC:ERROR:") {
			return errors.New(strings.TrimSpace(strings.TrimPrefix(l, "EDUALC:ERROR:")))
		}
	}
	return errors.New("SSH")
}
func (s Share) simpleCommand(mode string) (string, error) {
	data, e := s.remote(mode).CombinedOutput()
	if e != nil {
		return "", resultError(data)
	}
	return strings.TrimSpace(string(data)), nil
}
func run() error {
	a := os.Args[1:]
	if len(a) != 2 {
		return errors.New("ARG")
	}
	s, err := readShare(a[1])
	if err != nil {
		return err
	}
	switch a[0] {
	case "serve":
		s.notice("STARTING")
		err = s.serve()
		if err != nil {
			s.notice("ERROR:" + err.Error())
		} else {
			s.notice("OFF")
		}
		return err
	case "stop", "status", "repair":
		out, err := s.simpleCommand(a[0])
		if err == nil {
			fmt.Println(out)
		}
		return err
	}
	return errors.New("ARG")
}
func main() {
	if e := run(); e != nil {
		fmt.Println("ERROR:" + e.Error())
		os.Exit(1)
	}
}
