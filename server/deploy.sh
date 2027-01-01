#!/bin/bash
# Deploy Sovereign auth server to a fresh Ubuntu VPS.
# Usage: ssh root@YOUR_VPS_IP 'bash -s' < deploy.sh
set -e

apt-get update -qq
apt-get install -y -qq curl

# Node.js 20 LTS
if ! command -v node &>/dev/null; then
  curl -fsSL https://deb.nodesource.com/setup_20.x | bash -
  apt-get install -y -qq nodejs
fi

# App user and directory
id -u sovereign &>/dev/null || useradd -r -m -s /bin/bash sovereign
APP=/opt/sovereign-auth
mkdir -p $APP
cp -r . $APP/
cd $APP
chown -R sovereign:sovereign $APP

# Generate a fixed admin key if not set
if [ ! -f $APP/.env ]; then
  ADMIN_KEY=$(openssl rand -hex 32)
  echo "ADMIN_KEY=$ADMIN_KEY" > $APP/.env
  echo "PORT=3800" >> $APP/.env
  echo ""
  echo "========================================"
  echo "  ADMIN KEY (save this!):"
  echo "  $ADMIN_KEY"
  echo "========================================"
  echo ""
fi

su - sovereign -c "cd $APP && npm install --production"

# systemd service
cat > /etc/systemd/system/sovereign-auth.service <<EOF
[Unit]
Description=Sovereign Auth Server
After=network.target

[Service]
Type=simple
User=sovereign
WorkingDirectory=$APP
EnvironmentFile=$APP/.env
ExecStart=/usr/bin/node server.js
Restart=always
RestartSec=5

[Install]
WantedBy=multi-user.target
EOF

systemctl daemon-reload
systemctl enable sovereign-auth
systemctl restart sovereign-auth

echo ""
echo "Sovereign auth running on port 3800"
echo "Check status: systemctl status sovereign-auth"
echo "View logs:    journalctl -u sovereign-auth -f"
