# MidMinusApp

Система собирает показания из WeakApp, складывает их в очередь, пишет в PostgreSQL и показывает на дашборде. Источник специально отвечает медленно и с ошибками: уже принятые данные при этом не теряются.

## Что установить

- [Docker](https://docs.docker.com/get-docker/) с Docker Compose
- Git

Этого достаточно, чтобы поднять весь стенд. Отдельно ставить .NET, Node.js, PostgreSQL или RabbitMQ не нужно.

## Как поднять

1. Склонируйте репозиторий и откройте его каталог.
2. Скопируйте пример настроек в `.env`. Файл `.env` в git не попадает.

   Windows (PowerShell):

   ```powershell
   Copy-Item .env.example .env
   ```

   Linux и macOS:

   ```bash
   cp .env.example .env
   ```

3. При необходимости поменяйте пароли в `.env`. Ключ WeakApp оставьте `supersecret`: источник принимает только его.
4. Соберите и запустите сервисы:

   ```bash
   docker compose up --build
   ```

Первый запуск дольше следующих: Docker скачивает образы и собирает WeakApp из его репозитория. Дождитесь, пока контейнеры станут healthy.

Остановить стенд: `docker compose down`. Данные Postgres и RabbitMQ лежат в томах и переживают перезапуск. Чтобы начать с пустой базы, удалите тома: `docker compose down -v`.

## Куда открыть

| Что | Адрес |
|---|---|
| Дашборд | http://localhost:3000 |
| GraphQL | http://localhost:5001/graphql |
| REST | http://localhost:5001/api/readings |
| RabbitMQ UI | http://localhost:15672 |
| WeakApp | http://localhost:8080 |

В RabbitMQ UI войдите логином и паролем из `.env` (`RABBITMQ_USER` и `RABBITMQ_PASSWORD`). GraphQL в браузере открывает Nitro. Если схема не загрузилась сама, в Connection Settings укажите HTTP endpoint `http://localhost:5001/graphql` и SDL `http://localhost:5001/graphql?sdl`. REST на том же порту отдаёт те же показания JSON-ом, например `/api/readings/latest`.

Проверка, что сервисы живы: `http://localhost:5001/health` и `http://localhost:5002/health`.

## Что считать нормальным

WeakApp — слабый источник. Он может ответить через 30–35 секунд, вернуть 429, 5xx или пустой список. Ingestor ждёт ответ до 45 секунд, повторяет временные сбои и сам не падает. Опрос идёт примерно раз в 10 секунд.

Пока не прошёл первый удачный опрос и Processor не записал строки, на дашборде пустые карточки и график с надписью «No readings». Это ожидаемо в первые секунды после запуска, а иногда и дольше, если WeakApp как раз отвечает ошибкой. Подождите около минуты: цифры появятся сами, дальше экран обновляется по мере новых записей.

Демо-данные в обычном compose выключены. Дашборд показывает только то, что успел записать живой конвейер.

## Документы

- [Solution Design](docs/solution-design.md) — устройство системы, контракты и схема базы
- [Roadmap](docs/ROADMAP.md) — нарезка работы на задачи
