# LinkNat Directory 0.5.0

Python 3.10+、systemd、Nginx。仅缓存加密的 IPv4 UDP 映射，90 秒过期；不代理游戏流量。一个服务实例对应一个发布者。`GET /` 返回版本，`POST /v1/endpoint` 保持 v1 协议。

1. 为自己的域名准备 HTTPS 证书。将本目录内容放在 `/opt/linknat`，把 `http.conf`、`https.conf`、`deploy.sh` 和 `reload-linknat` 中的 `linknat.example.com` 改成自己的小写域名，核对证书路径。
2. 在 Windows 网关以运行 LinkNat 的用户身份打开管理员 PowerShell，执行以下命令。只将输出的 64 位十六进制摘要存为服务器 `/opt/linknat/publisher.sha256`（ASCII）。不要上传 `.bin` 或分享 `Data`。

```powershell
Add-Type -AssemblyName System.Security
$domain = 'linknat.example.com'
$dest = "D:\Program Files\LinkNat\Data\publisher-$domain.bin"
if (Test-Path -LiteralPath $dest) { throw 'Publisher already exists' }
$raw = New-Object byte[] 32
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($raw)
[IO.File]::WriteAllBytes($dest,[Security.Cryptography.ProtectedData]::Protect($raw,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser))
$hash = [Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::ASCII.GetBytes([Convert]::ToBase64String($raw)))
[BitConverter]::ToString($hash).Replace('-','').ToLowerInvariant()
```

3. 以 root 身份检查脚本及站点冲突。在启用 `sites-enabled` 的 Ubuntu 上创建 `/etc/nginx/sites-enabled/linknat` 到 `/etc/nginx/sites-available/linknat` 的符号链接，然后运行 `sh /opt/linknat/deploy.sh`。脚本会替换同名站点、重启 LinkNat 并重新加载 Nginx。`reload-linknat` 是可选的 Certbot 续期钩子。
4. 在网络设置中启用 HTTPS 同步。客户端需填写相同域名和网络密码，双方仍需交换公钥。
