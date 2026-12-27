#!/bin/bash
set -euo pipefail
cd /opt/linknat-v2
chmod 755 .
chmod 644 api.py admin.html
install -d -m 700 /etc/linknat-v2
if ! test -f /etc/linknat-v2/admin; then
    (umask 077; openssl rand -hex 32 > /etc/linknat-v2/admin)
fi
printf 'PUBLIC_IP=%s\n' "$1" > /etc/linknat-v2/address
if test -f core.zip || ! test -x easytier-core; then
    if ! test -f core.zip; then
        curl -fsSL --max-time 80 https://github.com/EasyTier/EasyTier/releases/download/v2.7.2/easytier-linux-x86_64-v2.7.2.zip -o core.zip
    fi
    echo '5778924eea15fc83f5019cbc26f578bb7d20e9e597c9306244d3561304b1329f  core.zip' | sha256sum -c -
    unzip -p core.zip '*/easytier-core' > core.tmp
    chmod 755 core.tmp
    mv core.tmp easytier-core
fi
./easytier-core --version
install -m644 linknat-v2.service /etc/systemd/system/
systemctl daemon-reload
systemctl enable linknat-v2
systemctl restart linknat-v2
sleep 1
curl -fsS --unix-socket /run/linknat-v2/api.sock http://localhost/admin -o /dev/null
conf=/etc/nginx/sites-available/linknat
if ! grep -q '/run/linknat-v2/' "$conf"; then
    grep -q 'location = /v1/endpoint' "$conf"
    cp -p "$conf" /etc/linknat-v2/before-v2.conf
    sed -i '/location = \/v1\/endpoint/i\
    location = /admin { proxy_pass http://unix:/run/linknat-v2/api.sock:; }\
    location ^~ /v2/ {\
        client_max_body_size 64k;\
        client_body_buffer_size 64k;\
        limit_req zone=linknat_rate burst=20 nodelay;\
        limit_req_status 429;\
        proxy_pass http://unix:/run/linknat-v2/api.sock:;\
    }' "$conf"
    if ! nginx -t || ! systemctl reload nginx; then
        cp -p /etc/linknat-v2/before-v2.conf "$conf"
        exit 1
    fi
fi
