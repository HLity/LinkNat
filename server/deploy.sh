#!/bin/sh
set -eu
cd /opt/linknat
install -d /etc/linknat
install -m 644 publisher.sha256 /etc/linknat/
install -m 644 linknat.service /etc/systemd/system/
systemctl daemon-reload
systemctl enable linknat
systemctl restart linknat
cat http.conf https.conf > /etc/nginx/sites-available/linknat.next
mv /etc/nginx/sites-available/linknat.next /etc/nginx/sites-available/linknat
if ! nginx -t; then
    cp http.conf /etc/nginx/sites-available/linknat
    exit 1
fi
systemctl reload nginx
sleep 1
systemctl is-active linknat
curl -fsS --resolve linknat.example.com:443:127.0.0.1 https://linknat.example.com/
