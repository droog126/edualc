package main

import (
	"github.com/pkg/sftp"
	"os"
	"path/filepath"
	"testing"
)

func TestFilesAndBoundaries(t *testing.T) {
	base := t.TempDir()
	dir := filepath.Join(base, "共享文件夹")
	if e := os.Mkdir(dir, 0755); e != nil {
		t.Fatal(e)
	}
	outside := filepath.Join(base, "unshared.txt")
	if e := os.WriteFile(outside, []byte("private"), 0644); e != nil {
		t.Fatal(e)
	}
	if e := os.WriteFile(filepath.Join(dir, "验证 文件.txt"), []byte("visible"), 0644); e != nil {
		t.Fatal(e)
	}
	s := Share{Name: "测试 目录", Folder: dir, Mode: "ro"}
	root, e := s.open()
	if e != nil {
		t.Fatal(e)
	}
	defer root.Close()
	h := &shareFS{root: root, readonly: true}
	for _, name := range []string{"/../unshared.txt", "/c:/dir", "//other/access", "/file:stream", "/.hidden/../bad", "/NUL", "/COM2", "/odd.", "/odd ", "/x\\y", "/a/b\x00"} {
		if _, e := localPath(name); e == nil {
			t.Fatal("invalid path accepted", name)
		}
	}
	f, e := h.open(&sftp.Request{Filepath: "/验证 文件.txt"}, false)
	if e != nil {
		t.Fatal(e)
	}
	f.Close()
	request := &sftp.Request{Filepath: "/验证 文件.txt", Flags: 2 | 16}
	if _, e = h.open(request, true); e == nil {
		t.Fatal("read-only opening")
	}
	if e = h.Filecmd(&sftp.Request{Filepath: request.Filepath, Method: "Remove"}); e == nil {
		t.Fatal("read-only delete")
	}
	if e = os.Link(outside, filepath.Join(dir, "link")); e != nil {
		t.Fatal(e)
	}
	h.readonly = false
	if _, e = h.open(&sftp.Request{Filepath: "/link"}, false); e == nil {
		t.Fatal("read hardlink")
	}
	if _, e = h.open(&sftp.Request{Filepath: "/link", Flags: 2 | 16}, true); e == nil {
		t.Fatal("write hardlink")
	}
	if v, e := os.ReadFile(outside); e != nil || string(v) != "private" {
		t.Fatal("unshared file touched")
	}
	if e = h.Filecmd(&sftp.Request{Filepath: "/", Method: "Rmdir"}); e == nil {
		t.Fatal("removed root")
	}
	if e = h.Filecmd(&sftp.Request{Filepath: "/ref", Method: "Symlink", Target: outside}); e == nil {
		t.Fatal("accepted link")
	}
	if e = h.Filecmd(&sftp.Request{Filepath: "/验证 文件.txt", Method: "Rename", Target: "/../bad"}); e == nil {
		t.Fatal("move outside")
	}
}
func TestShareNames(t *testing.T) {
	for _, n := range []string{"..", "../folder", "A:B", " test", "end.", "a/b", "a\\b", "%path%", "-unknown"} {
		s := Share{Name: n, Folder: "D:\\项目", Mode: "rw"}
		if s.valid() {
			t.Fatal("accepted invalid alias", n)
		}
	}
	s := Share{Name: "folder", Folder: "D:\\", Mode: "ro"}
	if s.valid() {
		t.Fatal("accepted drive root")
	}
}
