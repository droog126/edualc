// SSHFS sees only the directory tree explicitly selected by the user.
// There is no Windows SSH service, command execution, network listener, or user login.
package main

import (
	"errors"
	"github.com/pkg/sftp"
	"golang.org/x/sys/windows"
	"io"
	"io/fs"
	"os"
	"path"
	"path/filepath"
	"strings"
	"syscall"
	"unicode/utf8"
)

type shareFS struct {
	root     *os.Root
	readonly bool
}

func simple(err error) error {
	if err == nil {
		return nil
	}
	if errors.Is(err, fs.ErrNotExist) {
		return fs.ErrNotExist
	}
	if errors.Is(err, fs.ErrPermission) {
		return fs.ErrPermission
	}
	if errors.Is(err, fs.ErrExist) {
		return fs.ErrExist
	}
	return sftp.ErrSSHFxFailure
}
func regular(info os.FileInfo) bool {
	if info == nil || !(info.IsDir() || info.Mode().IsRegular()) {
		return false
	}
	attr, ok := info.Sys().(*syscall.Win32FileAttributeData)
	return !ok || attr.FileAttributes&syscall.FILE_ATTRIBUTE_REPARSE_POINT == 0
}
func localPath(name string) (string, error) {
	if name == "/" || name == "." {
		return ".", nil
	}
	name = strings.TrimPrefix(name, "/")
	if name == "" || !utf8.ValidString(name) || strings.ContainsAny(name, "\\:\x00*?\"<>|") || !fs.ValidPath(name) {
		return "", fs.ErrPermission
	}
	for _, part := range strings.Split(name, "/") {
		if part == "." || part == ".." || strings.HasSuffix(part, ".") || strings.HasSuffix(part, " ") || strings.ContainsFunc(part, func(r rune) bool { return r < 32 }) {
			return "", fs.ErrPermission
		}
	}
	v, err := filepath.Localize(name)
	if err != nil || !filepath.IsLocal(v) {
		return "", fs.ErrPermission
	}
	return v, nil
}
func (h *shareFS) name(name string, create bool) (string, error) {
	p, err := localPath(name)
	if err != nil {
		return "", err
	}
	if p == "." {
		return p, nil
	}
	current := "."
	for _, component := range strings.Split(p, string(os.PathSeparator)) {
		current = filepath.Join(current, component)
		fi, err := h.root.Lstat(current)
		if err != nil {
			if create && current == p && errors.Is(err, fs.ErrNotExist) {
				return p, nil
			}
			return "", simple(err)
		}
		if !regular(fi) || (current != p && !fi.IsDir()) {
			return "", fs.ErrPermission
		}
	}
	return p, nil
}
func checkHandle(f *os.File) error {
	var data windows.ByHandleFileInformation
	if windows.GetFileInformationByHandle(windows.Handle(f.Fd()), &data) != nil ||
		data.FileAttributes&(windows.FILE_ATTRIBUTE_REPARSE_POINT|windows.FILE_ATTRIBUTE_DIRECTORY) != 0 ||
		data.NumberOfLinks != 1 {
		return fs.ErrPermission
	}
	return nil
}
func (h *shareFS) open(r *sftp.Request, write bool) (*os.File, error) {
	flags := r.Pflags()
	if write && h.readonly {
		return nil, fs.ErrPermission
	}
	p, err := h.name(r.Filepath, write && flags.Creat)
	if err != nil {
		return nil, err
	}
	if p == "." {
		return nil, fs.ErrPermission
	}
	mode := os.O_RDONLY
	if write {
		mode = os.O_WRONLY
		if flags.Read {
			mode = os.O_RDWR
		}
		if flags.Creat {
			mode |= os.O_CREATE
		}
		if flags.Excl {
			mode |= os.O_EXCL
		}
	}
	// Validate the actual open file before truncating. Never write through a hardlink.
	f, err := h.root.OpenFile(p, mode, 0644)
	if err != nil {
		return nil, simple(err)
	}
	if err = checkHandle(f); err == nil && write && flags.Trunc {
		err = f.Truncate(0)
	}
	if err != nil {
		f.Close()
		return nil, simple(err)
	}
	return f, nil
}
func (h *shareFS) Fileread(r *sftp.Request) (io.ReaderAt, error) {
	f, e := h.open(r, false)
	if e != nil {
		return nil, e
	}
	return f, nil
}
func (h *shareFS) Filewrite(r *sftp.Request) (io.WriterAt, error) {
	f, e := h.open(r, true)
	if e != nil {
		return nil, e
	}
	return f, nil
}
func (h *shareFS) OpenFile(r *sftp.Request) (sftp.WriterAtReaderAt, error) {
	f, e := h.open(r, true)
	if e != nil {
		return nil, e
	}
	return f, nil
}
func (h *shareFS) rename(r *sftp.Request, replace bool) error {
	if h.readonly {
		return fs.ErrPermission
	}
	from, err := h.name(r.Filepath, false)
	if err != nil {
		return err
	}
	to, err := h.name(r.Target, true)
	if err != nil {
		return err
	}
	if from == "." || to == "." {
		return fs.ErrPermission
	}
	if !replace {
		if _, e := h.root.Lstat(to); e == nil && !strings.EqualFold(from, to) {
			return fs.ErrExist
		}
	}
	return simple(h.root.Rename(from, to))
}
func (h *shareFS) PosixRename(r *sftp.Request) error { return h.rename(r, true) }
func (h *shareFS) Filecmd(r *sftp.Request) error {
	if h.readonly {
		return fs.ErrPermission
	}
	if r.Method == "Rename" {
		return h.rename(r, false)
	}
	if r.Method == "PosixRename" {
		return h.rename(r, true)
	}
	if r.Method == "Link" || r.Method == "Symlink" {
		return sftp.ErrSSHFxOpUnsupported
	}
	p, err := h.name(r.Filepath, r.Method == "Mkdir")
	if err != nil {
		return err
	}
	if p == "." {
		return fs.ErrPermission
	}
	switch r.Method {
	case "Mkdir":
		return simple(h.root.Mkdir(p, 0755))
	case "Rmdir", "Remove":
		fi, err := h.root.Lstat(p)
		if err != nil {
			return simple(err)
		}
		if fi.IsDir() != (r.Method == "Rmdir") {
			return fs.ErrPermission
		}
		return simple(h.root.Remove(p))
	case "Setstat":
		flags, attr := r.AttrFlags(), r.Attributes()
		if attr == nil {
			return sftp.ErrSSHFxBadMessage
		}
		if flags.Size || flags.Acmodtime {
			info, e := h.root.Lstat(p)
			if e != nil {
				return simple(e)
			}
			if !info.IsDir() {
				f, e := h.root.OpenFile(p, os.O_WRONLY, 0)
				if e != nil {
					return simple(e)
				}
				defer f.Close()
				if e = checkHandle(f); e != nil {
					return e
				}
				if flags.Size {
					if int64(attr.Size) < 0 {
						return fs.ErrInvalid
					}
					if e = f.Truncate(int64(attr.Size)); e != nil {
						return simple(e)
					}
				}
			} else if flags.Size {
				return fs.ErrPermission
			}
			if flags.Acmodtime {
				return simple(h.root.Chtimes(p, attr.AccessTime(), attr.ModTime()))
			}
		}
		// Windows permissions are never reassigned on behalf of the guest.
		return nil
	default:
		return sftp.ErrSSHFxOpUnsupported
	}
}

type info struct {
	os.FileInfo
	ro bool
}

func (i info) Uid() uint32 { return 1000 }
func (i info) Gid() uint32 { return 1000 }
func (i info) Mode() os.FileMode {
	m := os.FileMode(0644)
	if i.IsDir() {
		m = os.ModeDir | 0755
	} else if i.Name() == "lk" || strings.EqualFold(path.Ext(i.Name()), ".sh") {
		m = 0755
	}
	if i.ro || i.FileInfo.Mode()&0200 == 0 {
		m &^= 0222
	}
	return m
}

type listing []os.FileInfo

func (a listing) ListAt(dest []os.FileInfo, off int64) (int, error) {
	if off < 0 || off >= int64(len(a)) {
		return 0, io.EOF
	}
	n := copy(dest, a[off:])
	if n < len(dest) {
		return n, io.EOF
	}
	return n, nil
}
func (h *shareFS) Filelist(r *sftp.Request) (sftp.ListerAt, error) {
	p, err := h.name(r.Filepath, false)
	if err != nil {
		return nil, err
	}
	switch r.Method {
	case "List":
		f, e := h.root.Open(p)
		if e != nil {
			return nil, simple(e)
		}
		defer f.Close()
		items, e := f.Readdir(-1)
		if e != nil {
			return nil, simple(e)
		}
		out := make(listing, 0, len(items))
		for _, item := range items {
			if !regular(item) {
				continue
			}
			if _, e := localPath(item.Name()); e == nil {
				out = append(out, info{item, h.readonly})
			}
		}
		return out, nil
	case "Lstat", "Stat":
		fi, e := h.root.Lstat(p)
		if e != nil {
			return nil, simple(e)
		}
		if !regular(fi) {
			return nil, fs.ErrPermission
		}
		return listing{info{fi, h.readonly}}, nil
	default:
		return nil, sftp.ErrSSHFxOpUnsupported
	}
}
func (h *shareFS) StatVFS(r *sftp.Request) (*sftp.StatVFS, error) {
	p, e := windows.UTF16PtrFromString(h.root.Name())
	if e != nil {
		return nil, fs.ErrInvalid
	}
	var avail, total, free uint64
	if e = windows.GetDiskFreeSpaceEx(p, &avail, &total, &free); e != nil {
		return nil, simple(e)
	}
	s := &sftp.StatVFS{Bsize: 4096, Frsize: 4096, Blocks: total / 4096, Bfree: free / 4096, Bavail: avail / 4096, Namemax: 255, Flag: 2}
	if h.readonly {
		s.Flag |= 1
	}
	return s, nil
}
