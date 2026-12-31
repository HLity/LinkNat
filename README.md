# LinkNat 1.1.0

为可信朋友组建 IPv4 虚拟局域网。支持 TCP、UDP、UDP+TCP，以及手动连接或自建服务分发地址。

## [下载正式版](https://github.com/HLity/LinkNat/releases/latest)

| 文件 | 用途 |
| --- | --- |
| `LinkNat-Setup-1.1.0-x64.exe` | Windows x64 完整版，包含成员列表、诊断和延迟曲线 |
| `LinkNatLite-Setup-1.1.0-x64.exe` | Windows x64 简洁版，独立安装 |
| `LinkNat-1.1.0-android.apk` | Android 13+，ARM64 |
| `LinkNat-Server-1.1.0-r1.zip` | 可选的 Linux x86_64 地址服务和管理后台，单服务部署 |

Windows 两版均为自包含安装程序，包含 .NET 桌面运行时、EasyTier、NATMap、Wintun 和 Packet.dll。安装到 `D:\Program Files`，需管理员权限。两版一次只运行一个。Android 内置原生库，首次连接需同意系统 VPN 授权。

## 加入网络

- **邀请码**：管理员先在自建服务的 `/admin` 设置邀请码。成员选择“加入网络”，输入域名和邀请码。Android 作为连接方，至少需要一个有可达地址的成员，或开启 VPS 中转。
- **手动**：Windows 创建网络，朋友选择手动连接，填写可达的节点地址和相同密码。双协议的 TCP 和 UDP 公网端口可能不同，分开填写。获得映射不代表公网一定可达。
- **联机**：通过成员的 `10.78.0.x` 虚拟地址访问游戏服务。双协议不是带宽叠加，也不保证消除丢包。请仅邀请可信成员，保留系统防火墙并按需放行服务。

0.5.x 的 WireGuard 网络与 1.1.0 不互通。完整版可覆盖普通版，保留旧配置文件；所有成员升级后需重新加入。旧 Preview 独立目录不会自动卸载。

## 服务端

见 [部署说明](server/v2/README.md)。不用 VPS 也可手动连接。邀请码不是管理员密钥，勿公开分享。服务端负责分配地址和网络密钥，只使用信任的 HTTPS 服务。

## 从源码构建

使用 PowerShell 7，工作文件位于仓库上一级目录。请在干净目录构建，不要把签名文件、Data 或个人配置加入仓库。

- Windows：.NET 8 SDK、Inno Setup 6、`../ChineseSimplified.isl`。准备 EasyTier 2.7.2 Windows x86_64 官方 ZIP 为 `../et-checked.zip`、NATMap Windows x64、Wintun 0.14.1 和相应许可证。用 7-Zip `e WinPcap_4_1_3.exe -aou -r Packet.dll` 解出官方 WinPcap 4.1.3 的 x64 `Packet_2.dll`，放到 `../wpc-files/`。核对 `Preview/Build.ps1` 中路径和哈希，运行 `./Preview/Build.ps1`、`./Preview/Build.ps1 -Lite`。
- Android：JDK 17、Android SDK 35，按 `Android/Build.ps1` 调整路径，运行 `./Android/Build.ps1`。构建脚本校验固定版本的 ARM64 JNI 库，使用本机签名。原生库来源：[easytier-miuix](https://github.com/qingkong9579/easytier-miuix/tree/d76cba02f85df0ab29711e5cdf65842a893e702e)，[EasyTier 2.7.1 源码](https://github.com/EasyTier/EasyTier/tree/v2.7.1/easytier-contrib/easytier-android-jni)。
- `Desktop`、`Trial.iss` 和根目录 `Build.ps1` 是旧版组件，不参与本版客户端构建。服务端已移除 `/v1/endpoint`。
