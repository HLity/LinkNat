# LinkNat Server 1.1.0

适用 Ubuntu 22.04 x86_64，系统需有 Python 3.10+、systemd、Nginx、openssl、curl、unzip。发布包附带已固定校验值的 EasyTier Linux 核心 `core.zip`，不要单独解压该文件。

1. 准备专用 HTTPS 域名和证书。在 `/etc/nginx/sites-available/linknat` 配置对应的 HTTPS server，启用站点。已有 LinkNat v1 站点可直接使用；全新站点需在 `http` 上下文定义 `limit_req_zone $binary_remote_addr zone=linknat_rate:1m rate=5r/s;`，在 HTTPS server 内单独一行加入 `location = /v1/endpoint { return 404; }` 作为插入位置。建议关闭此站点访问日志，并设置 `add_header Cache-Control "no-store" always;`。
2. 将本目录文件及 `core.zip` 放入 `/opt/linknat-v2/`，备份站点配置。检查部署脚本，以 root 运行 `bash /opt/linknat-v2/deploy.sh 你的公网IPv4`。脚本安装并重启独立的 systemd 服务，首次部署会插入 Nginx 路由，检查配置后重载。
3. 通过安全终端读取 `/etc/linknat-v2/admin`，在 `https://你的域名/admin` 登录并设置邀请码。不要向成员发送管理密钥。若需更换管理密钥，安全替换该文件（root 所有、权限 600）后重启 `linknat-v2`。
4. 默认只同步地址，不中转。若启用中转，需允许 TCP 和 UDP 31880 入站；成员将获得服务器真实 IPv4，流量可能产生费用。关闭中转无需关闭目录服务。

每个实例支持一个网络。服务端保存邀请码的加盐摘要、网络密钥和设备地址分配；近期在线成员保留约 70 秒。重设邀请码会生成新网络密钥并关闭中转，不会立即断开已建立的点对点连接。请让所有成员停止并重新加入网络。
