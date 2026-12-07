param([string]$ServerHost='YOUR_SERVER_IP',[string]$ServerUser='ubuntu',[string]$SshKeyPath=(Join-Path $env:USERPROFILE '.ssh\xiaochaling_deploy_ed25519'))
$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$stamp=Get-Date -Format 'yyyyMMdd-HHmmss'
$stage=Join-Path $projectRoot ('work\payment-deploy-'+$stamp)
New-Item -ItemType Directory -Path "$stage\service","$stage\buy" -Force | Out-Null
$files=@('main.mjs','service.mjs','schema.sql','payments.mjs','payment-schema.sql','alipay-provider.mjs','package.json','package-lock.json')
foreach($name in $files){Copy-Item -LiteralPath "$projectRoot\private\server\$name" -Destination "$stage\service"}
foreach($name in @('index.html','buy.css','buy.js')){Copy-Item -LiteralPath "$projectRoot\site\download\buy\$name" -Destination "$stage\buy"}
Copy-Item -LiteralPath "$projectRoot\site\deployment\quota-guard-payments.conf" -Destination $stage
$archive=$stage+'.zip'
Compress-Archive -Path "$stage\*" -DestinationPath $archive
$sshArgs=@('-i',$SshKeyPath,'-o','IdentitiesOnly=yes','-o','BatchMode=yes','-o','StrictHostKeyChecking=yes')
& scp @sshArgs $archive ('{0}@{1}:/tmp/cqg-pay-{2}.zip' -f $ServerUser,$ServerHost,$stamp)
if($LASTEXITCODE -ne 0){throw 'Preview upload failed'}
$remote=@'
set -eu
STAMP=__STAMP__
TARGET=/opt/codex-quota-guard
STAGE=/opt/cqg-payment-stage-$STAMP
BACKUP=/var/backups/codex-quota-guard/payment-preview-$STAMP
sudo test -f /var/lib/codex-quota-guard/server-secrets.json
sudo python3 - <<'PY'
import os,json
p='/var/lib/codex-quota-guard/payment-config.json'
if os.path.exists(p):
 c=json.load(open(p))
 if c.get('salesEnabled') or c.get('appApproved') or c.get('merchantVerified'):
  raise SystemExit('Refusing to change an already configured live payment service')
PY
sudo install -d -m 0755 -o ubuntu -g ubuntu "$STAGE"
unzip -q /tmp/cqg-pay-$STAMP.zip -d "$STAGE"
cd "$STAGE/service"
PATH=/opt/node-v24.18.0-linux-x64/bin:$PATH npm ci --omit=dev --ignore-scripts --no-audit --no-fund >/dev/null
/opt/node-v24.18.0-linux-x64/bin/node --input-type=module -e "await import('./service.mjs'); await import('./alipay-provider.mjs')"
sudo install -d -m 0700 "$BACKUP"
sudo cp -a "$TARGET" "$BACKUP/service"
sudo cp -a /etc/nginx/snippets/quota-guard.conf "$BACKUP/quota-guard.conf"
if [ -f /etc/nginx/snippets/quota-guard-payments.conf ]; then sudo cp -a /etc/nginx/snippets/quota-guard-payments.conf "$BACKUP/quota-guard-payments.conf"; fi
if [ -d /var/www/codex-quota-guard/buy ]; then sudo cp -a /var/www/codex-quota-guard/buy "$BACKUP/buy"; fi
sudo python3 - "$BACKUP" <<'PY'
import os,sqlite3,sys
os.umask(0o077)
src=sqlite3.connect('file:/var/lib/codex-quota-guard/licenses.sqlite?mode=ro',uri=True)
dest=sqlite3.connect(sys.argv[1]+'/licenses.sqlite')
src.backup(dest);dest.close();src.close()
PY
rollback() {
  sudo cp -a "$BACKUP/service/." "$TARGET/"
  sudo cp -a "$BACKUP/quota-guard.conf" /etc/nginx/snippets/quota-guard.conf
  if [ -f "$BACKUP/quota-guard-payments.conf" ]; then sudo cp -a "$BACKUP/quota-guard-payments.conf" /etc/nginx/snippets/quota-guard-payments.conf; fi
  if [ -d "$BACKUP/buy" ]; then sudo cp -a "$BACKUP/buy/." /var/www/codex-quota-guard/buy/; fi
  sudo nginx -t && sudo systemctl reload nginx
  sudo systemctl restart codex-quota-guard
  echo 'Preview deployment failed; previous code and routes restored. Database preserved.'
}
trap 'rollback' ERR
sudo cp -a "$STAGE/service/." "$TARGET/"
sudo install -d -m 0755 /var/www/codex-quota-guard/buy
for file in index.html buy.css buy.js; do sudo install -m 0644 "$STAGE/buy/$file" "/var/www/codex-quota-guard/buy/$file"; done
sudo install -m 0644 "$STAGE/quota-guard-payments.conf" /etc/nginx/snippets/quota-guard-payments.conf
if ! sudo grep -q '^include /etc/nginx/snippets/quota-guard-payments.conf;' /etc/nginx/snippets/quota-guard.conf; then
  echo 'include /etc/nginx/snippets/quota-guard-payments.conf;' | sudo tee -a /etc/nginx/snippets/quota-guard.conf >/dev/null
fi
sudo nginx -t
sudo systemctl restart codex-quota-guard
sleep 1
curl -fsS http://localhost:3019/health >/dev/null
curl -fsS http://localhost:3019/payments/config | /opt/node-v24.18.0-linux-x64/bin/node -e "let s='';process.stdin.on('data',d=>s+=d).on('end',()=>{if(JSON.parse(s).salesEnabled!==false)process.exit(1)})"
sudo systemctl reload nginx
trap - ERR
echo "BACKUP=$BACKUP"
echo 'PAYMENTS_PREVIEW_DEPLOYED_SALES_DISABLED'
'@
$remote=$remote.Replace('__STAMP__',$stamp).Replace("`r",'')
$output=$remote | & ssh @sshArgs ('{0}@{1}' -f $ServerUser,$ServerHost) 'bash -s'
$result=$LASTEXITCODE
$output | Set-Content -LiteralPath (Join-Path $projectRoot 'work\payment-deployment-result.txt')
$output
if($result -ne 0){throw 'Payment preview deployment failed; inspect protected backup'}
