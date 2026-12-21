# 01 — Azure subscription & VM

## §0. Chốt subscription (👤 ông, trước mọi thứ)

1. Đăng ký **Azure free account** (cần thẻ để xác minh, không bị trừ tiền nếu **không** nâng pay-as-you-go). Ghi lại ngày kích hoạt = **T0**.
   - Đặt lịch nhắc (Google Calendar) **T0 + 22 ngày**: bắt đầu `09-subscription-migration.md`. Hạn chót chuyển xong: **T0 + 27**.
   - Không có thẻ → bỏ bước này, dùng thẳng Azure for Students.
2. Cài Azure CLI trong WSL: `curl -sL https://aka.ms/InstallAzureCLIDeb | sudo bash`, rồi `! az login`.
3. Kiểm tra region được phép + quota (chạy trên **cả 2** subscription — free và Students — để chọn region dùng được cho cả hai, giúp bước chuyển sau này):
   ```bash
   az account list -o table
   az account set -s <subscription-id>
   az policy assignment list --query "[].{name:displayName, params:parameters}" -o json
   az vm list-usage --location <region> -o table
   az vm list-skus --location <region> --size Standard_B2 --all -o table
   ```
   Ưu tiên `southeastasia` (Singapore). Cần: quota ≥ 2 vCPU dòng `Basv2` hoặc `BS`, SKU `Standard_B2as_v2` hoặc `Standard_B2ms` không có `NotAvailableForSubscription`.
4. Gửi Claude output 3 lệnh trên → Claude chốt SKU + region và ghi vào `DECISIONS.md`.

## §1. Resource cần tạo (🤖 viết script `deploy/provision/create-azure-resources.sh`, 👤 chạy)

| Resource | Cấu hình |
|---|---|
| Resource group | `rg-apcs-prod` |
| VM | `vm-apcs-prod`, Ubuntu 24.04 LTS, SKU theo §0, admin user `azureuser`, **SSH key only** |
| OS disk | Premium SSD **P6 64 GB** (nằm trong free 12 tháng) |
| Public IP | Standard, **Static**, DNS label `apcs-prod-<random>` (dùng tạm trước khi có domain) |
| NSG | Inbound: 22 từ **IP ông** (`/32`), 80 & 443 từ Any, 5432 từ Any (**tạm**, ghi chú go-live). Không mở 2510, 6379, 8080, 3000 |
| Storage account | `stapcsbackup<random>`, Standard **LRS**, container `apcs-backups` (private), lifecycle: xoá blob > 35 ngày |
| Auto-shutdown | **Tắt** (prod phải chạy 24/7) |

Script dùng `az group create`, `az vm create --image Ubuntu2404 --size <sku> --os-disk-size-gb 64 --storage-sku Premium_LRS --public-ip-sku Standard --public-ip-address-allocation static --ssh-key-values ~/.ssh/apcs_azure.pub`, `az network nsg rule create ...`, `az storage account create ...`, `az storage account management-policy create ...`. Idempotent (check tồn tại trước khi tạo) vì sẽ chạy lại khi chuyển subscription.

## §2. Bootstrap VM (🤖 viết `deploy/provision/bootstrap-vm.sh`, chạy qua SSH)

Script idempotent, chạy được lại trên VM mới:

1. `apt update && apt upgrade -y`, cài `unattended-upgrades`, `fail2ban` (sshd jail), `htop`, `jq`.
2. Tắt SSH password + root login (`/etc/ssh/sshd_config.d/99-apcs.conf`).
3. Swap 4 GB (`/swapfile`, `vm.swappiness=10`).
4. Cài Docker Engine + compose plugin từ repo chính thức Docker; log driver `local` với `max-size 20m` (`/etc/docker/daemon.json`).
5. Tạo user `deploy` (thuộc group `docker`), `authorized_keys` = public key riêng cho GitHub Actions (`~/.ssh/apcs_deploy`).
6. Tạo `/opt/apcs/{deploy,env,backups,releases}`, owner `deploy`, `chmod 700 /opt/apcs/env`.
7. Timezone `Asia/Ho_Chi_Minh`.
8. `docker login ghcr.io` bằng PAT classic scope `read:packages` (👤 ông tạo PAT, nhập khi script hỏi; không lưu vào repo).

Lưu ý: Docker publish port **bỏ qua ufw** → chỉ dựa vào NSG + bind `127.0.0.1` cho port nội bộ. Không bật ufw để tránh hiểu nhầm.

## §3. Tạm thời trước khi có domain

Dùng `<ip>.sslip.io` (hoặc DNS label Azure `apcs-prod-xxx.<region>.cloudapp.azure.com`) làm `APP_DOMAIN` → Caddy vẫn xin được cert Let's Encrypt → test được cookie `__Host-` (cần HTTPS). Khi có domain thật chỉ đổi `APP_DOMAIN` + `App__BaseUrl` + `Cors__AllowedOrigins` + rebuild FE (biến `NEXT_PUBLIC_*`).

## §4. Kiểm chứng

- [ ] `ssh deploy@<ip>` vào được bằng key, password bị từ chối.
- [ ] `docker run --rm hello-world` chạy bằng user `deploy`.
- [ ] `free -h` thấy swap 4 GB; `timedatectl` = Asia/Ho_Chi_Minh.
- [ ] Từ máy ngoài: `nc -zv <ip> 2510` và `6379` **fail**; `80/443` mở.
- [ ] `az storage blob upload` thử 1 file vào `apcs-backups` OK.
- [ ] Theo dõi credit: Azure portal → Subscriptions → Cost analysis, xem **mỗi tuần** (ghi vào `PROGRESS.md`).
