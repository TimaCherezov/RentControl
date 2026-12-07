# Деплой RentControl в Yandex Cloud (Managed Kubernetes + Managed PostgreSQL)

Минимальная конфигурация для запуска по **HTTP и публичному IP** (без домена и HTTPS).

## Отличия от локального `k8s/` (minikube)

- Нет `10-postgres.yaml` — используется **Yandex Managed Service for PostgreSQL** (базы `maindb` и `paymentsdb`).
- Сервисы переведены с `NodePort` на `ClusterIP`, входной трафик разруливает **Ingress (`ingress-nginx`)** с маршрутизацией `/api`, `/api/invoices`, `/images`, `/hubs` (SignalR WebSockets) и `/`.
- Образы берутся из `ghcr.io/timacherezov/rentcontrol/*:latest` вместо `:local`.

## 1. Инфраструктура в Yandex Cloud

1. **VPC и подсеть** (например, в зоне `ru-central1-a`).
2. **Security Group** в этой VPC:
   - входящий `TCP 80` с `0.0.0.0/0`;
   - входящий `TCP 5432`, `6432` внутри подсети / от нод K8s;
   - весь трафик внутри группы безопасности (`self`);
   - health-check'и балансировщика YC (`198.18.235.0/24`, `198.18.248.0/24`);
   - исходящий трафик `0.0.0.0/0` разрешён (для пулла образов из `ghcr.io` и отправки OTel-трейсов).
3. **Managed Service for PostgreSQL**:
   - создать кластер в той же VPC и Security Group;
   - создать две базы данных: `maindb` и `paymentsdb`, и пользователя с правами на обе;
   - сохранить FQDN хоста (вида `c-<id>.rw.mdb.yandexcloud.net`).
4. **Managed Service for Kubernetes**:
   - зональный мастер + группа узлов (например, 1 нода `standard-v3`, 4 vCPU / 8 GB RAM, 50 GB `network-ssd`, с включённым **публичным IP** на ноде).

## 2. Подключение и установка Ingress

```bash
yc managed-kubernetes cluster get-credentials <cluster-name> --external

helm repo add ingress-nginx https://kubernetes.github.io/ingress-nginx
helm repo update
helm install ingress-nginx ingress-nginx/ingress-nginx \
  --namespace ingress-nginx --create-namespace

# Дождаться белого IP балансировщика (EXTERNAL-IP)
kubectl -n ingress-nginx get svc ingress-nginx-controller -w
```

## 3. Заполнение `05-config.yaml` и деплой

Перед `kubectl apply` подставьте свои значения в `k8s/yc/05-config.yaml` (локально, не коммитя секреты в git):
- `REPLACE_WITH_EXTERNAL_IP` → `EXTERNAL-IP` балансировщика из шага 2;
- `REPLACE_WITH_PG_FQDN`, `REPLACE_WITH_PG_USER`, `REPLACE_WITH_PG_PASSWORD` → параметры Managed PostgreSQL;
- `REPLACE_WITH_RABBITMQ_PASSWORD` → пароль для RabbitMQ;
- `REPLACE_WITH_BASE64_CREDENTIALS` → Basic-токен для OTel (если используется).

Применить манифесты:

```bash
kubectl apply -f k8s/yc/00-namespace.yaml
kubectl apply -f k8s/yc/05-config.yaml
kubectl apply -f k8s/yc/15-rabbitmq.yaml
kubectl -n rentcontrol rollout status deployment/rabbitmq --timeout=300s

kubectl apply -f k8s/yc/20-main-api.yaml \
  -f k8s/yc/25-payments-api.yaml \
  -f k8s/yc/30-main-worker.yaml \
  -f k8s/yc/35-realtime-api.yaml \
  -f k8s/yc/40-front.yaml \
  -f k8s/yc/45-ingress.yaml
```

## 4. Проверка

```bash
kubectl -n rentcontrol get pods,svc,ingress
kubectl -n rentcontrol logs deploy/main-api
kubectl -n rentcontrol logs deploy/payments-api
```

После запуска всех подов приложение доступно по `http://<EXTERNAL-IP>/`.
Для доступа к RabbitMQ UI при необходимости используйте проброс порта:

```bash
kubectl -n rentcontrol port-forward svc/rabbitmq 15672:15672
```
