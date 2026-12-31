# LinkNat Server 1.1.0 r1

Ubuntu 22.04 x86_64，需 Python 3.10+、systemd、运行中的 Nginx、openssl、curl、unzip。发布包附带 EasyTier 核心 `core.zip`，无需单独解压。

1. 准备专用域名和 `/etc/letsencrypt/live/域名/` 下的证书。检查 `nginx.conf`，脚本会替换整个 LinkNat 站点，HTTP 验证目录为 `/var/www/linknat-acme`。自定义站点请先调整模板。
2. 在 `/root` 下的独立目录解压，核对脚本，以 root 运行 `bash deploy.sh 你的域名 你的公网IPv4`。支持新装、原双服务部署升级和重复部署。旧 `/v1/endpoint` 将停用，不再支持旧版 WireGuard 地址发布。服务名统一为 `linknat`，`/v2/` 仅为接口版本。
3. 升级时会短暂断开同步和 VPS 中转。原配置和程序保存在输出的 root 专用备份目录，状态位于备份的 `state`。失败时需手动恢复。备份含敏感信息，验证成功后妥善保管或清理。
4. 管理密钥位于 `/etc/linknat/admin`，仅在自己的 HTTPS `/admin` 使用，轮换后重启 `linknat`。首次安装需设置邀请码。升级保留原邀请码和成员地址，**不要重新设置邀请码**，否则会更换网络密钥并关闭中转。

每个实例一个网络，状态位于 `/var/lib/linknat/room.json`。默认只同步，在线记录保留约 70 秒。手动启用中转需允许 TCP 和 UDP 31880，成员会获得服务器公网 IPv4，可能产生流量费用。
