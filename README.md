<div align="center">

# MidMinusApp

**Показания датчиков в реальном времени из источника, который постоянно сбоит**

![.NET 10](https://img.shields.io/badge/.NET-10-143d7a?logo=dotnet&logoColor=white)
![React 19](https://img.shields.io/badge/React-19-143d7a?logo=react&logoColor=white)
![PostgreSQL 16](https://img.shields.io/badge/PostgreSQL-16-143d7a?logo=postgresql&logoColor=white)
![RabbitMQ 3](https://img.shields.io/badge/RabbitMQ-3-143d7a?logo=rabbitmq&logoColor=white)
![Docker Compose](https://img.shields.io/badge/Docker-Compose-c6a15b?logo=docker&logoColor=white)

[Быстрый старт](#быстрый-старт) · [Как устроено](#как-устроено) · [Экраны](#экраны) · [Тесты](#тесты) · [Документы](#документы)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/rooms-dark.png">
  <img src="docs/images/rooms-light.png" alt="Дашборд: последние показания в шести комнатах" width="900">
</picture>

</div>

MidMinusApp опрашивает WeakApp, проводит показания через очередь, сохраняет их в PostgreSQL и сразу показывает на дашборде. WeakApp намеренно ненадёжен: часто отвечает ошибкой, иногда присылает пустой список или молчит полминуты. Система рассчитана на это и не теряет то, что уже приняла.

## Что умеет

- **Переживает сбои источника.** Повторяет временные ошибки, соблюдает лимит запросов и делает паузу, если источник не отвечает.
- **Не теряет принятое.** Сообщение уходит из очереди только после записи в базу. То, что записать не удалось, попадает в отдельную очередь для разбора.
- **Отсеивает повторы.** Одно и то же сообщение, доставленное дважды, даёт одну строку в базе.
- **Обновляется само.** Новые показания появляются на экране без перезагрузки страницы.
- **Отдаёт данные через GraphQL и REST:** последние значения, историю и сводки по комнатам и типам.

## Быстрый старт

Нужны [Docker](https://docs.docker.com/get-docker/) с Docker Compose и Git. Остальное соберётся в контейнерах.

```bash
git clone https://github.com/viktartolstsik-droid/MidMinusApp.git
cd MidMinusApp
cp .env.example .env
docker compose up --build -d --wait
```

Команды одинаковы для PowerShell, Linux и macOS. Когда последняя завершится, откройте **[localhost:3000](http://localhost:3000)**. Первый запуск дольше следующих: Docker скачивает образы и собирает сервисы.

> [!NOTE]
> Первые показания появляются примерно через минуту, иногда позже: источник может начать с ошибки. До этого на дашборде написано «No readings».

| Что | Адрес |
|---|---|
| Дашборд | [localhost:3000](http://localhost:3000) |
| GraphQL | [localhost:5001/graphql](http://localhost:5001/graphql) |
| REST | [localhost:5001/api/readings/latest](http://localhost:5001/api/readings/latest) |
| RabbitMQ | [localhost:15672](http://localhost:15672) |
| Jaeger, путь показаний | [localhost:16686](http://localhost:16686) |

<details>
<summary><b>Настройки и пароли</b></summary>

<br>

Для запуска на своём компьютере в `.env` ничего менять не нужно. Логин и пароль для RabbitMQ лежат там же.

Если стенд будет доступен другим по сети, задайте свои `POSTGRES_PASSWORD` и `RABBITMQ_PASSWORD` до первого запуска. Пароли сохраняются вместе с данными, поэтому поменять их позже одной правкой `.env` не получится.

</details>

<details>
<summary><b>Остановить или начать заново</b></summary>

<br>

```bash
docker compose down      # остановить, данные сохранятся
docker compose down -v   # остановить и удалить все данные
```

</details>

<details>
<summary><b>Если что-то не работает</b></summary>

<br>

- **Долго нет данных.** Посмотрите `docker compose logs -f ingestor`. Ошибки 429 и 5xx от WeakApp — это нормально, опрос продолжится сам.
- **Контейнер не становится healthy.** `docker compose ps` покажет какой, а `docker compose logs <сервис>` — почему.
- **Порт занят.** Стенду нужны порты 3000, 5001, 5002, 5432, 5672, 8080, 15672 и 16686.
- **GraphQL не загрузил схему.** В Connection Settings укажите endpoint `http://localhost:5001/graphql` и схему `http://localhost:5001/graphql?sdl`.

</details>

## Как устроено

```mermaid
flowchart LR
    weakapp([WeakApp]) -->|опрос| ingestor[Ingestor]
    ingestor --> queue[[RabbitMQ]]
    queue --> processor[Processor]
    processor -->|запись| db[(PostgreSQL)]
    db -->|чтение| graphql[GraphQL]
    graphql --> frontend[Дашборд]
    processor -->|новое показание| notification[Notification]
    notification -->|SignalR| frontend
```

| Сервис | Что делает | На чём |
|---|---|---|
| [Ingestor](src/Ingestor) | Опрашивает WeakApp каждые 10 секунд и кладёт показания в очередь | .NET, Polly |
| [Processor](src/Processor) | Проверяет показания, убирает повторы, пишет в базу | .NET, EF Core |
| [GraphQL](src/GraphQL) | Отдаёт показания и сводки через GraphQL и REST | .NET, Hot Chocolate |
| [Notification](src/Notification) | Сообщает дашборду о новых записях | .NET, SignalR |
| [Frontend](src/Frontend) | Показывает комнаты, графики и сводки | React, Apollo, Recharts |

Путь каждого опроса виден в [Jaeger](http://localhost:16686): выберите сервис `ingestor` и нажмите Find Traces. На одной шкале времени будут запрос к WeakApp с повторами, отправка в очередь и запись в базу. Jaeger помнит последние 500 путей и забывает их после перезапуска.

## Экраны

**Charts** — как менялись показания в каждой комнате за выбранный период.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/charts-dark.png">
  <img src="docs/images/charts-light.png" alt="Графики показаний по комнатам за декабрь" width="900">
</picture>

**Summaries** — среднее, минимум, максимум и последнее значение по комнатам и типам.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/summaries-dark.png">
  <img src="docs/images/summaries-light.png" alt="Сводные таблицы по комнатам и типам показаний" width="900">
</picture>

Светлая и тёмная темы переключаются кнопкой в шапке.

## Тесты

Для сервисов нужны .NET 10 SDK и запущенный Docker: часть тестов поднимает настоящие PostgreSQL и RabbitMQ. Для дашборда нужен Node.js 22.

```bash
dotnet test tests/Ingestor.Tests
dotnet test tests/Processor.Tests
dotnet test tests/GraphQL.Tests
dotnet test tests/Notification.Tests

cd src/Frontend
npm ci
npm test
```

В каждом PR GitHub Actions собирает и проверяет те сервисы, которые он затрагивает.

## Документы

- [Solution Design](docs/solution-design.md) — решения, контракты и схема базы
- [Архитектура C4](docs/architecture-c4.md) — схемы от общего вида до контейнеров
- [Roadmap](docs/ROADMAP.md) — как работа разбита на задачи
