# Windows 控制中心

在一个窗口里启动或关闭 edualc，查看服务状态，并把多个 Windows 文件夹实时挂到桌面和终端。每个目录可以单独选择只读或读写。

[日常使用](#从桌面使用) · [批量挂载](#一次挂载多个目录) · [权限和断开](#更改权限和断开共享) · [本机构建](#从源码构建) · [排错](#检查和排错)

> **适用环境**　这套控制中心管理本机已有的 Debian / QEMU 虚拟机。若你使用 Docker Desktop，可继续使用[原版启动脚本](../scripts/start.ps1)。下方截图取自控制中心，目录和状态使用示例数据。

## 从桌面使用

双击桌面或开始菜单中的 **edualc 控制中心**。点击 **启动 edualc**，待状态变为 **正在运行**，即可打开 Claude 桌面、控制台、终端或浏览器。首页下方显示当前目录在两边的路径。点目录名可切换查看，点 **复制路径** 可将容器路径粘贴给助手。

<p align="center"><img src="images/control-center.png" width="674" alt="控制中心运行中，三个应用服务就绪，四个网页入口可用，下方显示 client 的 Windows 和容器路径" /></p>

关闭控制窗口会保留当前会话。要释放虚拟机资源，请先保存工作，再点 **关闭 edualc** 并确认。F5 或 **刷新** 会重新检查服务和共享状态。

## 一次挂载多个目录

1. 选择 **管理共享 → 批量添加**，按住 Ctrl 或 Shift 多选文件夹。跨盘添加时，点 **继续选择**。如果只需添加一个目录，也可以选 **添加文件夹** 并粘贴路径。
2. 每行都可以修改 **挂载名称**。下方的 edualc 路径会跟着变化，Windows 原目录名称保持不变。
3. 只勾选需要编辑的目录旁边的 **允许读写**。确认数量和目标路径后点击 **确认挂载**。关机时也可先保存设置。

<p align="center"><img src="images/batch-add.png" width="688" alt="批量添加窗口，三个文件夹中仅 client 勾选允许读写，第二个同名目录使用 client-2" /></p>

例如，开发时要编辑代码、读取素材、对照旧版代码，可以这样设置。

| 本机目录 | 挂载名称 | 容器路径 | 权限 |
| --- | --- | --- | --- |
| `D:\work\client` | `client` | `/workspace/project/client` | 读写 |
| `E:\design\assets` | `assets` | `/workspace/project/assets` | 只读 |
| `E:\archive\client` | `client-2` | `/workspace/project/client-2` | 只读 |

同一路径会去重。两个目录都叫 `client` 时，第二个会建议使用 `client-2`。如果虚拟机里已有同名普通目录，控制中心会保留原内容并提示改名。

在容器终端可以这样查看。

```sh
ls -la /workspace/project
cd /workspace/project/client
ls -la
ls -la ../assets
```

## 更改权限和断开共享

<p align="center"><img src="images/shared-folders.png" width="666" alt="共享列表，client 为实时读写，assets 和 client-2 为实时只读，各自有切换权限和断开按钮" /></p>

| 操作 | 当前效果 | 下次启动 |
| --- | --- | --- |
| 改为只读 / 改为读写 | 仅切换所选目录的权限 | 按新权限连接 |
| 断开 | 取消挂载，保留路径和设置 | 保持断开，可手动连接 |
| 移除 | 取消挂载并清除本条设置，保留原文件 | 不再显示这条记录 |
| 关闭 edualc | 结束当前服务和虚拟机 | 恢复上次启用的目录 |

**读写共享直接操作原文件。** 共享范围包括所选目录下的文件和子目录，请先检查其中的敏感信息。不要同时给同一棵目录树设置相互冲突的权限，例如将父目录设为读写再将其中的子目录单独设为只读。对同一文件的多处编辑需要自行协调。只挂载子项目时，父目录中的 Git 历史和公共配置仍在共享范围外。

## 从源码构建

### 运行条件

- Windows x64，.NET Framework 4.8、PowerShell 7、Windows OpenSSH 客户端和 Go 1.25 或更新版本。共享组件使用独立的 Go 模块。
- 一台已准备好的本机 Debian 虚拟机。启动脚本使用 WHPX、QEMU、2 个虚拟处理器和 4 GiB 内存。把 `qemu-system-x86_64.exe` 加入 PATH，或将环境变量 `EDUALC_QEMU_EXE` 指向它。
- 虚拟机中的 edualc 安装在 `/home/edualc/edualc`。使用项目默认的 Compose 容器名、端口和工作目录映射。桌面和终端都需要把 `/home/edualc/edualc/workspace` 绑定到 `/workspace/project`。已构建容器镜像并配置 Docker Compose、`edualc-hostexec` 服务。
- 共享在 Debian 12、Linux 6.1 上验证。虚拟机需提供 Python 3、SSHFS 3、FUSE 和可用的 `/dev/fuse`。管理账号需要具备本机虚拟机的管理权限，能使用 Docker，能通过非交互 sudo 管理服务、关机和执行挂载助手。只在你管理的可信虚拟机内使用此功能。

### 准备虚拟机连接

此目录提供控制程序和已有虚拟机的启动脚本。虚拟机磁盘、登录密钥、容器数据及用户配置由本机保留。

1. 在 `windows/vm/` 放置已部署的 `edualc.qcow2`，已有的 cloud-init 初始化盘可放在同目录的 `seed.iso`。同一块磁盘只能由一个虚拟机实例使用。
2. 将 `vm/ssh_config.example` 复制为 `vm/ssh_config`，把 `IdentityFile` 指向本机已有的管理密钥。保留 `edualc-local`、`127.0.0.1` 和管理端口 `22837`。事先通过可信渠道核对虚拟机主机密钥，并将对应记录存入用户的 known_hosts。
3. 在 Debian 中确认已安装依赖。缺少 SSHFS 时可运行 `sudo apt-get install sshfs`。默认 SSH 连接只用于本机虚拟机，文件共享无须额外开放网络端口。

在仓库根目录用 PowerShell 7 执行以下命令。它会检查共享组件、编译两个程序、运行本机测试并创建快捷方式。去掉 `-InstallShortcuts` 可以只构建和测试。

```powershell
& .\windows\Build.ps1 -InstallShortcuts
```

两个程序应放在同一个 `control` 目录下，旁边保留 `vm` 目录。快捷方式安装到当前用户的桌面和开始菜单。新安装的共享列表为空。连接设置和状态保存在 `control/mounts/`，不要提交该目录。

## 检查和排错

- **运行详情** 显示虚拟机、应用服务、宿主工具、本地隧道、网页入口和已连接的目录数。也可以运行 `& .\windows\control\Edualc.exe --status | Out-String`。
- **仅一端可见** 时，刷新后在管理共享里点 **重连**。如果磁盘离线，先恢复本机路径。单个目录未能连接时其余目录仍可继续工作。
- **目录被占用** 时，在终端运行 `cd /workspace`，保存并关闭使用该目录的文件后再断开。
- **测试** 可在已启动的专用测试虚拟机上运行 `& .\windows\control\tests\Run.ps1 -Live`。测试创建临时文件夹，验证只读、双向访问、重名保护、独立断开和恢复，随后移除测试目录。普通构建测试无需运行中的虚拟机。
- **更新文档截图** 时可运行 `& .\windows\control\tests\Run.ps1 -Screenshots`。程序用示例数据渲染实际窗口内容，输出到 `windows/images/`。

### 工作方式

每个共享由独立的 `ProjectShare.exe` 提供文件访问。它通过已有的 SSH 连接使用 SSHFS 的标准输入输出模式。文件操作基于所选 Windows 目录的句柄，限制路径穿越、设备名、链接和重解析点。管理助手会核对容器和工作目录，只在目标路径上挂载或断开。共享进程随连接存在，关闭控制窗口后仍可使用文件。
