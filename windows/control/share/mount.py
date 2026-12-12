"""Guest half of a Windows folder share. Invoked over the existing local SSH session.
Only an empty dedicated child of the existing workspace is used as a mount point.
"""
import ctypes
import errno
import fcntl
import hashlib
import json
import os
from pathlib import Path
import stat
import subprocess
import sys
import time

SPACE = Path("/home/edualc/edualc/workspace")
NAME = bytes.fromhex(sys.argv[2]).decode("utf-8")
if not (1 <= len(NAME.encode()) <= 180 and NAME[0] not in (' ','.','-') and NAME[-1] not in (' ','.') and all(c.isalnum() or c in '_-. ()（）' for c in NAME)):
    raise SystemExit(2)
NAME_B = NAME.encode("utf-8")
DEST = SPACE / NAME
INSIDE = "/workspace/project/" + NAME
LABEL = "edualc-" + hashlib.sha256(NAME_B).hexdigest()[:16]
RUN = Path("/run") / LABEL
PERSIST = Path("/var/lib/edualc-folders")
RECEIPT = PERSIST / LABEL
STATE = RUN / "state"
STOP = RUN / "stop"
TARGETS = ("mini-cage-relay", "mini-cage-desktop")
FD_FLAGS = os.O_PATH | os.O_DIRECTORY | os.O_CLOEXEC | os.O_NOFOLLOW
lib = ctypes.CDLL(None, use_errno=True)
lib.open_tree.argtypes = [ctypes.c_int,ctypes.c_char_p,ctypes.c_uint]
lib.move_mount.argtypes = [ctypes.c_int,ctypes.c_char_p,ctypes.c_int,ctypes.c_char_p,ctypes.c_uint]
lib.umount2.argtypes = [ctypes.c_char_p,ctypes.c_int]
lib.setns.argtypes = [ctypes.c_int,ctypes.c_int]
CLONE_NEWNS = 0x20000
MOVE_MOUNT_F_EMPTY_PATH = 4
MOVE_MOUNT_T_EMPTY_PATH = 64
UMOUNT_NOFOLLOW = 8
MNT_DETACH = 2

class Refuse(Exception):
    pass

def check(ok, reason):
    if not ok:
        raise Refuse(reason)

def syscall(result):
    if result == -1:
        n = ctypes.get_errno()
        raise OSError(n, os.strerror(n))
    return result

def identity(s):
    return str(s.st_dev) + ":" + str(s.st_ino)

def record(text):
    stage = RUN / "result.tmp"
    stage.write_text(text)
    stage.replace(STATE)

def owned_mount(pid="self", target=str(DEST)):
    with open("/proc/%s/mountinfo" % pid) as f:
        found = [s.split(" - ",1)[1].split()[:2] for s in f if s.split()[4].replace("\\040"," ") == target]
    if not found:
        return False
    check(len(found)==1 and found[0] in (["fuse.sshfs",LABEL],["fuse",LABEL]), "CONFLICT")
    return True

def containers():
    command = ["/usr/bin/docker","inspect","--type","container","--format",
               "{{.Name}} {{.State.Pid}} {{range .Mounts}}{{if eq .Destination \"/workspace/project\"}}{{.Source}}{{end}}{{end}}", *TARGETS]
    response = subprocess.run(command,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,stdin=subprocess.DEVNULL,text=True,timeout=20)
    out=[]
    for row in response.stdout.splitlines():
        fields=row.split()
        check(len(fields)==3 and fields[0][1:] in TARGETS and fields[2]==str(SPACE),"WORKSPACE")
        if int(fields[1])>1: out.append(int(fields[1]))
    return out

def ensure_mountpoint():
    check(SPACE.resolve()==SPACE and SPACE.is_dir(), "WORKSPACE")
    if not DEST.is_symlink() and not DEST.exists():
        DEST.mkdir(mode=0o755)
        RECEIPT.write_text(identity(DEST.lstat()))
    check(not DEST.is_symlink() and RECEIPT.is_file() and DEST.is_dir(), "EXISTS")
    check(DEST.lstat().st_uid==0 and identity(DEST.lstat())==RECEIPT.read_text() and not any(DEST.iterdir()), "EXISTS")

def remove_empty_point():
    if RECEIPT.exists() and not owned_mount():
        if DEST.exists() and not DEST.is_symlink() and identity(DEST.lstat())==RECEIPT.read_text():
            if not any(DEST.iterdir()): DEST.rmdir()
        RECEIPT.unlink(missing_ok=True)

def project_view(pid, attach, lazy=False):
    # Docker's workspace binds are private. Clone *only* the fixed submount into
    # each running view. The processes and their permissions stay unchanged.
    # Use file descriptors, not container tools, for the entire operation.
    with open("/proc/self/ns/mnt","rb") as origin, open("/proc/%d/ns/mnt"%pid,"rb") as target:
        mounted=owned_mount(pid,INSIDE)
        if mounted == attach: return
        base=Path("/proc/%d/root/workspace/project"%pid)
        check(os.path.samestat(base.stat(), SPACE.stat()), "WORKSPACE")
        cwd=os.open(".",FD_FLAGS)
        parent=os.open(base,FD_FLAGS)
        clone=destfd=-1
        try:
            check(os.path.samestat(os.fstat(parent), SPACE.stat()),"WORKSPACE")
            if attach:
                check(owned_mount() and RECEIPT.exists(),"WORKSPACE")
                destfd=os.open(NAME_B,FD_FLAGS,dir_fd=parent)
                check(identity(os.fstat(destfd))==RECEIPT.read_text(),"EXISTS")
                clone=syscall(lib.open_tree(-100,bytes(DEST),os.O_CLOEXEC|1))
            syscall(lib.setns(target.fileno(),CLONE_NEWNS))
            try:
                if attach:
                    syscall(lib.move_mount(clone,b"",destfd,b"",MOVE_MOUNT_F_EMPTY_PATH | MOVE_MOUNT_T_EMPTY_PATH))
                else:
                    os.fchdir(parent)
                    syscall(lib.umount2(NAME_B, UMOUNT_NOFOLLOW | (MNT_DETACH if lazy else 0)))
            finally:
                syscall(lib.setns(origin.fileno(),CLONE_NEWNS))
                os.fchdir(cwd)
        finally:
            for fd in (cwd,parent,destfd,clone):
                if fd>=0: os.close(fd)
    check(owned_mount(pid,INSIDE)==attach,"VIEW")

def link_views():
    pids=containers()
    for pid in pids: project_view(pid,True)
    return len(pids)

def unmount(lazy=False):
    for pid in containers():
        try:
            project_view(pid,False,lazy)
        except (FileNotFoundError,ProcessLookupError):
            continue
    if owned_mount():
        syscall(lib.umount2(bytes(DEST),UMOUNT_NOFOLLOW | (MNT_DETACH if lazy else 0)))

def serve(mode):
    check(mode in ("rw","ro"),"MODE")
    with open(RUN / "lock","a") as lock:
        try: fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
        except BlockingIOError: raise Refuse("ALREADY")
        STOP.unlink(missing_ok=True)
        if owned_mount(): unmount(lazy=True)
        ensure_mountpoint()
        args=["/usr/bin/sshfs",":/",str(DEST),"-f","-o",
              "passive,allow_other,default_permissions,uid=1000,gid=1000,nosuid,nodev,disable_hardlink,sshfs_sync,dir_cache=no,entry_timeout=0.2,attr_timeout=0.2,negative_timeout=0,fsname="+LABEL+","+mode]
        proc=None
        record("starting")
        try:
            proc=subprocess.Popen(args,close_fds=True)
            end=time.monotonic()+45
            while not owned_mount():
                check(proc.poll() is None and time.monotonic()<end,"MOUNT")
                time.sleep(0.12)
            check(DEST.is_dir(),"SOURCE")
            count=link_views()
            record(mode)
            print("EDUALC:READY:"+mode+":"+str(count),file=sys.stderr,flush=True)
            while proc.poll() is None:
                if STOP.is_file():
                    STOP.unlink(missing_ok=True)
                    try:
                        unmount()
                        break
                    except OSError as exc:
                        if exc.errno!=errno.EBUSY: raise
                        link_views()
                        record("busy")
                try: proc.wait(timeout=0.5)
                except subprocess.TimeoutExpired: pass
        finally:
            try:
                if owned_mount(): unmount(lazy=True)
            finally:
                if proc is not None and proc.poll() is None:
                    try: proc.wait(timeout=3)
                    except subprocess.TimeoutExpired:
                        proc.terminate()
                        proc.wait(timeout=4)
                remove_empty_point()
                record("off")

def stop():
    with open(RUN/"lock","a") as lock:
        try:
            fcntl.flock(lock,fcntl.LOCK_EX|fcntl.LOCK_NB)
        except BlockingIOError:
            record("stopping")
            STOP.touch()
            until=time.monotonic()+40
            while time.monotonic()<until:
                state=STATE.read_text()
                if state=="busy": raise Refuse("BUSY")
                if state=="off": return
                time.sleep(0.2)
            raise Refuse("TIMEOUT")
        if owned_mount(): unmount(lazy=True)
        remove_empty_point()
        record("off")

def main():
    check(os.geteuid()==0 and SPACE.resolve()==SPACE,"WORKSPACE")
    for store in (RUN,PERSIST):
        store.mkdir(mode=0o700,exist_ok=True)
        info=store.lstat()
        check(stat.S_ISDIR(info.st_mode) and info.st_uid==0 and (info.st_mode & 0o077)==0,"WORKSPACE")
    action=sys.argv[1]
    if action=="stop": stop()
    elif action=="repair":
        check(owned_mount() and DEST.is_dir(),"MOUNT")
        print("EDUALC:VIEWS:"+str(link_views()),flush=True)
    elif action=="status":
        print("EDUALC:STATE:"+(STATE.read_text() if owned_mount() and STATE.exists() else "off"))
    else: serve(action)

try:
    main()
except Refuse as exc:
    print("EDUALC:ERROR:"+str(exc),file=sys.stderr,flush=True)
    sys.exit(2)
except OSError as exc:
    print("EDUALC:ERROR:OS"+str(exc.errno),file=sys.stderr,flush=True)
    sys.exit(3)
except Exception as exc:
    print("EDUALC:ERROR:"+type(exc).__name__,file=sys.stderr,flush=True)
    sys.exit(4)
