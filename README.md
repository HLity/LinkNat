# LinkNat 0.5.0

Windows 网关与 Android 客户端通过 WireGuard 组成 IPv4 虚拟网络。可手动填写公网 UDP 地址，也可自建 [地址同步服务](server/README.md)。同步服务只保存短期加密记录，不中转游戏流量。

## 使用

1. Windows x64 以管理员权限安装，默认目录为 `D:\Program Files\LinkNat`。网关需具备可从外网访问的 UDP 映射。默认使用本地 UDP 51820、51821 和 STUN `turn.cloudflare.com:3478`。
2. 网关地址为 `10.77.0.1`，每位成员使用不同的末段（2 至 254）。交换公钥，切勿发送私钥。只给可信成员开放完全互通，按需限制访问权限。
3. Windows 或 Android 13 及以上客户端填写网关公钥和地址，或填写相同的同步域名与网络密码。连接后用对方虚拟地址访问服务。

## 构建

- Windows：PowerShell 执行 `./Build.ps1` 生成独立 UDP 转发程序。执行 `dotnet publish Desktop -c Release -r win-x64 --self-contained true -o ../package`，将 `dist/LinkNat-Relay.exe` 放入同一输出目录。使用 Inno Setup 6 编译 `Trial.iss`，按脚本路径准备简体中文语言文件和可信的 WireGuard Windows 工具。请使用干净的打包目录。
- Android：使用 PowerShell 7、JDK 17 和 Android SDK 35。按 `Android/Build.ps1` 配置本地工具路径，准备解压的 WireGuard Tunnel 1.0.20260102（`../tunnel`）、AndroidX Collection 1.2.0（`../collection.jar`）、`../Apache-2.0.txt` 和自己的签名材料。运行 `./Android/Build.ps1`。签名密钥不随源码分发。
- VPS：参见 [部署说明](server/README.md)。
