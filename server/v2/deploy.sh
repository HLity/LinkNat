#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
domain=${1:?Usage: bash deploy.sh domain public-ipv4}
[[ $EUID == 0 && $domain =~ ^[a-zA-Z0-9-]+(\.[a-zA-Z0-9-]+)+$ ]]
ip=$(python3 -c 'import ipaddress,sys; print(ipaddress.IPv4Address(sys.argv[1]))' "${2:?public IPv4 required}")
site=/etc/nginx/sites-available/linknat
enabled=/etc/nginx/sites-enabled/linknat
units=/etc/systemd/system
[[ ! -e $enabled && ! -L $enabled || $(readlink -f "$enabled") == "$site" ]]
[[ -s /etc/letsencrypt/live/$domain/fullchain.pem && -s /etc/letsencrypt/live/$domain/privkey.pem ]]
[[ $PWD != /opt/linknat* ]]
if [[ -e /etc/linknat-v2 || -e /var/lib/private/linknat-v2 ]]; then
    [[ -s /etc/linknat-v2/admin && -d /var/lib/private/linknat-v2 ]]
    [[ ! -e /etc/linknat/admin && ! -e /var/lib/private/linknat && ! -e /var/lib/linknat ]]
    [[ ! -L /var/lib/linknat-v2 || $(readlink -f /var/lib/linknat-v2) == /var/lib/private/linknat-v2 ]]
    config=/etc/linknat-v2
elif [[ -e /etc/linknat/admin ]]; then
    [[ -s /etc/linknat/admin ]]
    config=/etc/linknat
else
    [[ ! -e /var/lib/private/linknat && ! -e /etc/linknat && ! -e /opt/linknat ]]
    config=
fi
echo '5778924eea15fc83f5019cbc26f578bb7d20e9e597c9306244d3561304b1329f  core.zip' | sha256sum -c -
python3 -B test_api.py
backup=$(mktemp -d /root/linknat-backup-XXXXXX)
echo "Backup: $backup"
install -d -m755 "$backup/app"
install -m644 api.py admin.html "$backup/app/"
unzip -p core.zip '*/easytier-core' > "$backup/app/easytier-core"
chmod 755 "$backup/app/easytier-core"
"$backup/app/easytier-core" --version
install -d -m700 "$backup/config"
if [[ -n $config ]]; then
    install -m600 "$config/admin" "$backup/config/admin"
else
    (umask 077; openssl rand -hex 32 > "$backup/config/admin")
fi
printf 'PUBLIC_IP=%s\n' "$ip" > "$backup/config/address"
sed "s/DOMAIN/$domain/g" nginx.conf > "$backup/site"
paths=()
services=()
for name in linknat linknat-v2; do
    for path in /opt/$name /etc/$name "$units/$name.service"; do
        if [[ -e $path ]]; then
            paths+=("$path")
        fi
    done
    if [[ -f $units/$name.service ]]; then
        services+=("$name")
    fi
done
mkdir "$backup/original"
if [[ -e $site ]]; then cp -a --parents "$site" "$backup/original/"; fi
if [[ ! -L $enabled ]]; then ln -s "$site" "$enabled"; fi
install -m644 "$backup/site" "$site"
if ! nginx -t; then
    if [[ -f $backup/original$site ]]; then
        cp -p "$backup/original$site" "$site"
    else
        unlink "$enabled"
        unlink "$site"
    fi
    exit 1
fi
for name in "${services[@]}"; do systemctl disable --now "$name"; done
if [[ -n $config ]]; then
    state=/var/lib/private/${config##*/}
    if [[ -d $state ]]; then cp -a "$state" "$backup/state"; fi
    if [[ $config == /etc/linknat-v2 ]]; then
        if [[ -L /var/lib/linknat-v2 ]]; then unlink /var/lib/linknat-v2; fi
        mv -T "$state" /var/lib/private/linknat
    fi
fi
for path in "${paths[@]}"; do
    mkdir -p "$backup/original${path%/*}"
    mv -T "$path" "$backup/original$path"
done
mv -T "$backup/app" /opt/linknat
mv -T "$backup/config" /etc/linknat
install -m644 linknat.service "$units/"
systemctl daemon-reload
systemctl enable --now linknat
curl --retry 5 --retry-connrefused --retry-all-errors --retry-delay 1 -fsS --unix-socket /run/linknat/api.sock http://localhost/admin -o /dev/null
systemctl reload nginx
