# LinkNat

Windows x64 IPv4 UDP 转发核心预览版。**不是完整客户端或安装程序**，不包含 WireGuard、个人密钥、网络配置或同步服务器。

## 使用

1. 在网关电脑上自行配置并启动 WireGuard，监听 UDP 51820，为每个成员单独配置公钥及虚拟地址。
2. 确认 UDP 51821 空闲。若正在使用旧版 PalRelay，请勿同时启动两个程序。
3. 解压并运行 `LinkNat-Relay.exe`。程序使用 `turn.cloudflare.com:3478` 进行 STUN 映射探测，显示公网 IPv4 地址和端口。仅将该地址提供给获授权的成员，作为网关的 WireGuard Endpoint。
4. 映射变化时需手动更新 Endpoint。按 Ctrl+C 停止转发。程序不修改防火墙，网络策略及 NAT 类型可能影响入站连接。

公网映射不保证连通。成员认证由 WireGuard 完成，转发器不提供成员隔离、访问控制或游戏端口限制。只应与可信成员组网。

## 构建

Windows x64，需 .NET Framework 4.x 编译器和 PowerShell。运行 `.\Build.ps1`，产物位于 `dist`。主分支推送触发构建，推送 `relay-v*` 标签发布 GitHub 预发布版本及 SHA-256 校验文件。
