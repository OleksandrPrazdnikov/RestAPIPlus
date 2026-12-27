# RestAPIPlus

Репозиторий содержит задания курса:

1. **Архитектура (task1).** Решение домашнего задания (`arch-hometask.jpg`): анализ текущей системы (Warehouse WinForms, BackOffice, Online Shop, Mobile App Service, общая SQL-база, сторонняя отчётность) и каркас целевого бэкенда.
   * Анализ проблем, целевая схема и план миграции: [docs/architecture.md](docs/architecture.md)
   * English documentation with diagrams: [docs/en/README.md](docs/en/README.md), всё одним файлом: [docs/en/architecture-homework.pdf](docs/en/architecture-homework.pdf)
   * Код: модульный монолит на .NET 10, который заменяет четыре копии Authentication/BLL/DAL одним API.
2. **Catalog Service (task2).** Слои бизнес-логики (BLL) и доступа к данным (DAL) для каталога (категории и товары) по Clean Architecture, каждый слой в отдельной сборке, хранилище SQL Server, а поверх них REST API с версионированием и OpenAPI-документацией по каждой версии. Подробности, правила, API, тестируемость и точки расширения: [src/CatalogService/README.md](src/CatalogService/README.md).
3. **Cart Service (task3, часть 2).** REST API корзины (получить корзину, добавить и удалить позицию) с версиями v1 и v2, хранилище MongoDB, документация OpenAPI генерируется при сборке из XML-комментариев. Подробности: [src/CartService/README.md](src/CartService/README.md).
4. **Брокер сообщений (task4, неделя 1).** Интеграционные события заказа (`OrderPlaced`, `StockReserved`, `OrderConfirmed` и др.) могут идти через Azure Service Bus (topic `shop-events`, подписка на сервис) вместо in-process шины. Переключается настройкой `Messaging:Transport`, локально работает на официальном эмуляторе в Docker. Подробности, настройка и тесты: [docs/en/06-messaging.md](docs/en/06-messaging.md). Заказ и его событие сохраняются в одной транзакции (transactional outbox), фоновый relay публикует их с повторами и после падения процесса: [docs/en/07-outbox.md](docs/en/07-outbox.md).
5. **Интеграция Catalog и Cart через брокер (task4, неделя 2).** Когда в Catalog Service меняется товар (имя, цена, картинка и т.д.), он публикует событие `ProductUpdated` в topic `catalog-events` Azure Service Bus, а Cart Service слушает подписку `cart-service` и обновляет этот товар во всех корзинах. Доставка гарантирована: событие сохраняется вместе с товаром в одной транзакции SQL Server (outbox) и публикуется с повторами, слушатель повторяет обработку с паузой и после 5 попыток отправляет сообщение в dead-letter queue, обработка идемпотентна по версии товара. Подробности, настройка и тесты: [docs/en/08-catalog-cart-integration.md](docs/en/08-catalog-cart-integration.md).
6. **Identity Management System (task5, часть 1).** Keycloak в контейнере, realm `restapiplus` импортируется из [deploy/keycloak/restapiplus-realm.json](deploy/keycloak/restapiplus-realm.json): роли `Manager` (права `Read`, `Create`, `Update`, `Delete`) и `StoreCustomer` (право `Read`), клиенты `shop-client` и `catalog-api`, тестовые пользователи `manager` и `customer`. Выдача токена, проверка (подпись по JWKS и introspection), refresh с ротацией и отзыв. Подробности: [docs/en/09-identity.md](docs/en/09-identity.md).
7. **Авторизация в Catalog и Cart (task5, часть 2).** Оба сервиса принимают один и тот же токен Keycloak (общий issuer, `aud` = `catalog-api`, `cart-api`). Catalog: чтение для любой роли, создание, изменение и удаление только для `Manager` (иначе 403). Cart: все эндпоинты для `Manager` и `StoreCustomer`, middleware логирует claims токена (сам токен не пишется), запрос к каталогу идёт с токеном пользователя. Подробности: [docs/en/10-authorization.md](docs/en/10-authorization.md).
8. **Code style и анализаторы (task6, часть 1).** Единые правила оформления кода для всех проектов решения: `.editorconfig` в корне, проверка при сборке и pre-push hook с `dotnet format`. Подробности: раздел [Code style](#code-style) ниже.
9. **SonarQube (task6, часть 2).** Локальный SonarQube в контейнере, анализ решения через `dotnet-sonarscanner`, исправлены все замечания уровня Major и выше. Подробности: раздел [SonarQube](#sonarqube) ниже.
10. **Зависимости в контейнерах.** Все внешние зависимости Catalog и Cart запускаются из готовых образов одним [docker-compose.yml](docker-compose.yml): SQL Server (Catalog), MongoDB (Cart, вместо встроенной LiteDB), эмулятор Azure Service Bus, Keycloak. Оба сервиса настроены на эти контейнеры. Подробности: [docs/en/11-containerized-dependencies.md](docs/en/11-containerized-dependencies.md).
11. **Сервисы в контейнерах.** Тот же [docker-compose.yml](docker-compose.yml) собирает и запускает Catalog и Cart вместе со всеми зависимостями: `docker compose up -d --build --wait` (или `podman compose`), проверка `./scripts/test-compose.ps1`. Подробности: [docs/en/12-containerized-services.md](docs/en/12-containerized-services.md).
12. **API Gateway (Ocelot).** Единая точка входа для клиентов Catalog и Cart: проект [src/ApiGateway](src/ApiGateway) на Ocelot 25 проксирует `/catalog/api/...` и `/cart/api/...`, агрегирует товар и его свойства в `GET /products/{id}/details` и показывает документацию обоих сервисов в одном Swagger UI (MMLib.SwaggerForOcelot). В Catalog добавлен эндпоинт свойств товара, изменение данных разрешено только роли `admin` (JWT Bearer от Keycloak), списки категорий и товаров кэшируются на 1 минуту. Подробности: раздел [API Gateway](#api-gateway) ниже и [docs/en/13-api-gateway.md](docs/en/13-api-gateway.md).
13. **GraphQL API для Catalog.** Рядом с REST API Catalog Service отвечает на GraphQL-запросы по адресу `/graphql` (Hot Chocolate 16, через шлюз `/catalog/graphql`): списки категорий и товаров (фильтр по категории, пагинация, категория товара как вложенный объект) и мутации добавления, изменения и удаления категорий и товаров с теми же ролями, что в REST. Без 1+N (DataLoader), только выбранные столбцы (проекции), пагинация и фильтр в SQL. Подробности: раздел [GraphQL API](#graphql-api) ниже.

## Структура

```
src/
  Shop.BuildingBlocks/   IModule, IEventBus (in-process), роли, обработка доменных ошибок -> ProblemDetails
  Shop.Contracts/        интеграционные события и контракт каталога, единственное, что модули знают друг о друге
  Shop.Messaging.AzureServiceBus/  транспорт событий через Azure Service Bus: publisher (IEventBus), hosted consumer, сериализация
  Modules/
    Shop.Catalog/        товары и цены (Online Shop, BackOffice)
    Shop.Ordering/       заказы: размещение (клиенты), подтверждение и отклонение (BackOffice)
    Shop.Warehouse/      остатки, резервирование, отгрузки, API для курьеров и WinForms-клиента склада
    Shop.Reporting/      read model продаж из событий, для стороннего сервиса отчётности
  Shop.Api/              хост: JWT от единого IdP, политики по ролям, rate limiting, OpenAPI, health checks
  ApiGateway/            API Gateway на Ocelot: маршруты в ocelot.json, агрегатор товара и свойств, Swagger обоих сервисов
  Shop.Observability/    OpenTelemetry для шлюза и сервисов: трейсы, метрики, логи в Application Insights, X-Trace-Id в ответе
  ApiCommon/             общее для API сервисов: версионирование, ProblemDetails, OpenAPI по версиям, доработки схем
  CatalogService/        task2, Catalog Service по Clean Architecture, по одной сборке на слой:
    CatalogService.Domain/          сущности Category и Product, их инварианты, базовые исключения
    CatalogService.Application/     BLL: сервисы категорий и товаров, правила каталога, интерфейсы репозиториев (порты)
    CatalogService.Contracts/       интеграционное событие ProductUpdated, единственное, что Cart Service знает о каталоге
    CatalogService.Infrastructure/  DAL: EF Core + SQL Server, репозитории, миграции, outbox и публикация событий
    CatalogService.Api/             REST API (ASP.NET Core, контроллеры, версии v1 и v2, OpenAPI, гипермедиа-ссылки)
  CartService/           task3, Cart Service, те же слои: Domain, Application, Infrastructure (MongoDB, слушатель ProductUpdated), Api
tests/
  ApiGateway.Tests/      тесты шлюза с настоящим ocelot.json перед поддельными сервисами: маршруты, токен, агрегат, Swagger
  Shop.Tests/            юнит-тесты агрегата Order и сквозные тесты API через WebApplicationFactory (в т.ч. через Service Bus, если он доступен)
  Shop.Messaging.Tests/  юнит-тесты транспорта Azure Service Bus (без брокера)
  CatalogService.UnitTests/         юнит-тесты домена, BLL и построения гипермедиа-ссылок (репозитории подменяются через NSubstitute)
  CatalogService.IntegrationTests/  интеграционные тесты DAL, BLL+DAL и HTTP API (WebApplicationFactory) на SQL Server LocalDB
  CartService.UnitTests/            юнит-тесты домена корзины и её use case-ов
  CartService.IntegrationTests/     интеграционные тесты репозитория MongoDB и HTTP API корзины, v1 и v2
  CatalogCart.EndToEndTests/        сквозные тесты Catalog -> Service Bus -> Cart (только с SHOP_SERVICEBUS_CONNECTION_STRING)
```

Зависимости слоёв Catalog Service направлены внутрь: `Infrastructure` → `Application` → `Domain`. `CatalogService.Api` это хост, он подключает `Application` и `Infrastructure` через `AddCatalogApplication()` и `AddCatalogInfrastructure(connectionString)`. Модульный монолит `Shop.*` и Catalog Service независимы друг от друга: Catalog Service не подключён к `Shop.Api`.

## Эндпоинты

| Клиент | Роль | Эндпоинты |
|--------|------|-----------|
| Online Shop, Customers App | `customer` | `GET /api/catalog/products` (анонимно), `POST /api/orders`, `GET /api/orders`, `GET /api/orders/{id}` |
| BackOffice | `backoffice` | `GET /api/backoffice/orders?status=`, `POST /api/backoffice/orders/{id}/confirm`, `.../reject`, `POST /api/catalog/products` |
| Warehouse App | `warehouse` | `GET /api/warehouse/stock`, `POST /api/warehouse/stock/{productId}/receipts`, `GET /api/warehouse/shipments` |
| Couriers App | `courier` | `GET /api/courier/shipments`, `POST /api/courier/shipments/{id}/pickup`, `.../deliver` |
| 3rd Party Reporting | `reporting` | `GET /api/reports/sales?from=&to=` |

## Catalog Service API

| Метод и путь | Действие |
|--------------|----------|
| `GET /api/v1/categories` | список категорий (v2: постраничный, `page`, `pageSize`) |
| `GET /api/v1/categories/{id}` | категория со ссылками (уровень 3) |
| `POST /api/v1/categories` | добавить категорию, `201` и `Location` |
| `PUT /api/v1/categories/{id}` | изменить категорию (необязательный `If-Match`, ответ с `ETag`) |
| `DELETE /api/v1/categories/{id}` | удалить категорию вместе с товарами (`409`, если есть подкатегории) |
| `GET /api/v1/products?categoryId=&page=&pageSize=` | список товаров с фильтром по категории и пагинацией, ссылки `first/prev/next/last` |
| `GET /api/v1/products/{id}` | товар со ссылками (уровень 3) |
| `GET /api/v1/products/{id}/properties` | свойства товара, словарь ключ/значение: `{"brand": "Samsung", "model": "S10", ...}` (данные захардкожены) |
| `POST /api/v1/products`, `PUT /api/v1/products/{id}`, `DELETE /api/v1/products/{id}` | добавить, изменить, удалить товар (`PUT` и `DELETE` принимают необязательный `If-Match`: устаревшая версия даёт `412`) |
| `GET /api/v1` | точка входа со ссылками на ресурсы |

Документация OpenAPI у каждой версии своя: `/openapi/v1.json` и `/openapi/v2.json`, интерактивная страница `/scalar`. Примеры запросов: [src/CatalogService/CatalogService.Api/CatalogService.Api.http](src/CatalogService/CatalogService.Api/CatalogService.Api.http).

```bash
./scripts/start-dependencies.ps1                             # зависимости в контейнерах, нужен PowerShell 7
dotnet run --project src/CatalogService/CatalogService.Api   # http://localhost:5090
```

## Запуск

```bash
dotnet test
```

Или по проектам:

```bash
dotnet test tests/Shop.Tests                         # тесты через Service Bus пропускаются без SHOP_SERVICEBUS_CONNECTION_STRING
dotnet test tests/Shop.Messaging.Tests
dotnet test tests/CatalogService.UnitTests
dotnet test tests/CartService.UnitTests
dotnet test tests/CartService.IntegrationTests       # нужен контейнер cart-mongo, либо CART_TEST_SERVER с другим сервером
dotnet test tests/CatalogService.IntegrationTests   # нужен SQL Server LocalDB, либо CATALOG_TEST_SERVER с другим сервером
dotnet test tests/CatalogCart.EndToEndTests         # SQL Server, MongoDB и Service Bus (эмулятор), иначе пропускаются
```

Интеграционные тесты Catalog Service сами создают временную базу `CatalogService_Tests_<guid>` через миграции и удаляют её после прогона. В режиме разработки Catalog Service сам создаёт рабочую базу и применяет миграции при запуске. Вручную это делает `dotnet ef database update`, выполненный в `src/CatalogService/CatalogService.Infrastructure` (строка подключения по умолчанию указывает на LocalDB, переопределяется переменной `CATALOG_CONNECTION_STRING`).

```bash
dotnet run --project src/Shop.Api --launch-profile http
```

Токены для локальной проверки выдаёт `dotnet user-jwts`, примеры запросов лежат в [src/Shop.Api/Shop.Api.http](src/Shop.Api/Shop.Api.http):

```bash
dotnet user-jwts create --project src/Shop.Api --name alice --role customer --audience http://localhost:5080
```

OpenAPI-описание в режиме разработки: `http://localhost:5080/openapi/v1.json`. В production адрес IdP задаётся в `appsettings.Production.json` (`Authentication:Schemes:Bearer:Authority`).

## Cart Service API

| Метод и путь | Действие |
|--------------|----------|
| `GET /api/v1/carts/{key}` | корзина: ключ и список позиций (`404`, если корзины нет) |
| `GET /api/v2/carts/{key}` | только список позиций |
| `POST /api/v{n}/carts/{key}/items` | добавить позицию, корзина создаётся при необходимости, `200` |
| `DELETE /api/v{n}/carts/{key}/items/{itemId}` | удалить позицию, `200` (`404`, если корзины или позиции нет) |

```bash
./scripts/start-dependencies.ps1                       # зависимости в контейнерах, нужен PowerShell 7
dotnet run --project src/CartService/CartService.Api   # http://localhost:5100, страница документации /scalar
```

Документы OpenAPI создаются при каждой сборке `CartService.Api` в `src/CartService/CartService.Api/openapi/` (по одному на версию) и отдаются в рантайме как `/openapi/v1.json` и `/openapi/v2.json`.

## Code style

Стиль кода основан на [соглашениях .NET](https://learn.microsoft.com/dotnet/csharp/fundamentals/coding-style/coding-conventions) и задан в [.editorconfig](.editorconfig) в корне решения, поэтому одинаково применяется в Visual Studio, Rider, VS Code и в командной строке.

* **Проверка при сборке.** [Directory.Build.props](Directory.Build.props) включает `EnforceCodeStyleInBuild`, анализаторы .NET (`AnalysisMode=Recommended`, `AnalysisLevel=latest`) и `TreatWarningsAsErrors`, так что нарушение правила ломает `dotnet build` и CI.
* **Сортировка using.** `dotnet_sort_system_directives_first = true`: `System.*` идут первыми, остальные по алфавиту (проверяет `dotnet format`).
* **Дополнительные правила, выключенные по умолчанию:**

  | Правило | Что проверяет | Уровень |
  |---------|---------------|---------|
  | `IDE0005` | лишние `using` | error |
  | `IDE0161` | file-scoped namespace (`namespace X;`) | warning |
  | `IDE0044` | поле, которое не меняется, должно быть `readonly` | warning |
  | `CA1805` | поле не инициализируется значением по умолчанию (`= 0`, `= null`) | warning |
  | `IDE1006` | именование: `_camelCase` для приватных полей, `IName` для интерфейсов, `PascalCase` для типов, членов и констант | warning |
  | `IDE0040`, `IDE0036`, `IDE0049`, `IDE0065` | явные модификаторы доступа, их порядок, `int` вместо `Int32`, `using` вне namespace | warning |

  Предупреждения тоже ломают сборку из-за `TreatWarningsAsErrors`. Код миграций EF Core помечен как сгенерированный и не проверяется.
* **Pre-push hook.** [.githooks/pre-push](.githooks/pre-push) запускает `dotnet format --verify-no-changes` и отменяет push, если код не соответствует правилам. Включается один раз после клонирования:

```bash
git config core.hooksPath .githooks
```

Исправить код автоматически и проверить вручную:

```bash
dotnet format RestAPIPlus.slnx --severity warn                         # исправить
dotnet format RestAPIPlus.slnx --severity warn --verify-no-changes     # только проверить
```

Пропустить проверку в крайнем случае: `git push --no-verify`.

## SonarQube

Метрики качества и возможные проблемы кода проверяются локальным SonarQube Community Build.

1. Запустить SonarQube в контейнере (Docker или Podman, нужно около 2 ГБ памяти) и дождаться, пока `http://localhost:9000/api/system/status` вернёт `"status":"UP"`:

```bash
docker run -d --name restapiplus-sonarqube -p 9000:9000 -e SONAR_ES_BOOTSTRAP_CHECKS_DISABLE=true \
  -v sonarqube_data:/opt/sonarqube/data -v sonarqube_extensions:/opt/sonarqube/extensions sonarqube:community
```

2. Войти на `http://localhost:9000` (первый вход `admin` / `admin`, SonarQube попросит сменить пароль), создать токен *My Account → Security → Global Analysis Token* и записать его в `.env` (файл не попадает в git): `SONAR_TOKEN=squ_...`.
3. Установить сканер (нужна Java 17+) и запустить анализ:

```powershell
dotnet tool install --global dotnet-sonarscanner
./scripts/sonar-analyze.ps1
```

Скрипт [scripts/sonar-analyze.ps1](scripts/sonar-analyze.ps1) выполняет `sonarscanner begin`, сборку решения и `sonarscanner end`, а отчёт открывается по адресу `http://localhost:9000/dashboard?id=RestAPIPlus`. Миграции EF Core исключены из анализа. Скрипт также обходит две особенности Windows: Java получает короткую папку для своего служебного сокета, а если Podman на WSL публикует порт только на `::1`, Java переключается на IPv6.

Результат первого анализа: 0 bugs, 0 vulnerabilities, рейтинги A, дублирование 0,8 %, Quality Gate пройден. Нашлось 6 замечаний уровня Major (`S6964`, under-posting): числовые поля запросов `AddCartItemRequest` (Cart) и `SaveProductRequest` (Catalog) без значения в JSON молча становились `0`. Теперь они помечены `[JsonRequired]`, а запрос без такого поля получает `400`. На это добавлены тесты. Остались 8 замечаний уровня Info. Замечаний уровня Major, Critical и Blocker нет.

## API Gateway

Шлюз [src/ApiGateway](src/ApiGateway) (Ocelot 25.0.3, MMLib.SwaggerForOcelot 11.0.0) стоит перед Catalog и Cart, клиенту нужен один адрес: `http://localhost:5000`.

```
клиент ──► api-gateway :5000 ──► /catalog/api/...  → catalog-service /api/...
                             ──► /cart/api/...     → cart-service    /api/...
                             ──► /products/{id}/details → GET товара + GET свойств из Catalog, один JSON
                             ──► /swagger          → OpenAPI обоих сервисов с путями шлюза + документ шлюза с агрегатом
```

Шлюз сам токен не проверяет: заголовок `Authorization` передаётся сервисам (в агрегате обоим запросам), решение (401, 403) принимает сервис, как и раньше.

| Метод и путь на шлюзе | Куда идёт |
|-----------------------|-----------|
| `GET, POST, PUT, PATCH, DELETE /catalog/api/{everything}` | Catalog `/api/{everything}`, например `/catalog/api/v1/products?page=1` |
| `GET, POST, PUT, PATCH, DELETE /cart/api/{everything}` | Cart `/api/{everything}`, например `/cart/api/v1/carts/{key}` |
| `GET, POST /catalog/graphql` | Catalog `/graphql`, GraphQL API (см. [GraphQL API](#graphql-api)) |
| `GET /products/{id}/details` | агрегат: `{"product": {...}, "properties": {...}}`; 404, если товара нет, 401 без токена |
| `GET /swagger` | Swagger UI: Catalog v1/v2, Cart v1/v2, Gateway (агрегат) |
| `GET /health` | состояние шлюза |

Маршруты: [src/ApiGateway/ocelot.json](src/ApiGateway/ocelot.json). В нём адреса для `dotnet run` (`localhost:5090`, `localhost:5100`), в docker-compose настройка `DownstreamHosts` переводит их на `catalog-service:8080` и `cart-service:8080`.

Требования к Catalog в этой задаче:

* **Свойства товара:** `GET /api/v{n}/products/{id}/properties` возвращает словарь ключ/значение (захардкоженные наборы, выбираются по id товара), 404 для несуществующего товара.
* **Безопасность:** POST, PUT, DELETE категорий и товаров только для роли `admin` (политика `AdminOnly`, JWT Bearer от Keycloak): без токена 401, с другой ролью (в том числе `Manager`) 403. Чтение по-прежнему для любой роли магазина.
* **Производительность:** списки категорий (v1 и v2) и товаров кэшируются на 1 минуту через ASP.NET Core Output Caching, отдельная запись на каждый путь и query string (страница, размер, категория). Любое успешное изменение каталога сразу сбрасывает кэш (тег `catalog-lists`). Клиенту отдаётся `Cache-Control: private, max-age=60`.

Запуск всего стека в контейнерах:

```powershell
podman compose up -d --build --wait   # или docker compose; шлюз: http://localhost:5000/swagger
```

Или локально (зависимости: `./scripts/start-dependencies.ps1`):

```powershell
dotnet run --project src/CatalogService/CatalogService.Api   # http://localhost:5090
$env:Catalog__BaseUrl = 'http://localhost:5090/'; dotnet run --project src/CartService/CartService.Api   # http://localhost:5100
dotnet run --project src/ApiGateway                          # http://localhost:5000/swagger
```

Токен администратора выдаёт Keycloak (пользователь `admin` / `Admin123!`, токен живёт 5 минут):

```powershell
$token = (Invoke-RestMethod -Method Post http://localhost:8180/realms/restapiplus/protocol/openid-connect/token -Body @{
    grant_type = 'password'; client_id = 'shop-client'; username = 'admin'; password = 'Admin123!'; scope = 'openid' }).access_token
Invoke-RestMethod http://localhost:5000/products/1/details -Headers @{ Authorization = "Bearer $token" }
```

В Swagger UI токен вставляется через кнопку *Authorize*. Swagger JSON через шлюз: `/swagger/docs/v1/catalog`, `/swagger/docs/v2/catalog`, `/swagger/docs/v1/cart`, `/swagger/docs/v2/cart`, агрегат: `/swagger/docs/gateway/gateway`.

Подробности и тесты: [docs/en/13-api-gateway.md](docs/en/13-api-gateway.md).

## Distributed tracing & logging

APM: **Azure Application Insights** (входит в Visual Studio Professional Subscription). Сервисы пишут телеметрию через **OpenTelemetry** и дистрибутив Azure Monitor (`Azure.Monitor.OpenTelemetry.AspNetCore` 1.6.0), поэтому код не привязан к вендору: тот же поток можно отправить в любой OTLP-бэкенд (Jaeger, Grafana, Aspire Dashboard), поменяв экспортёр.

Общий код в [src/Shop.Observability](src/Shop.Observability): одна строка `builder.AddObservability("<role>")` в `Program.cs` каждого сервиса.

| Сервис | Cloud role name (`service.name`) | Что попадает в трейс |
|--------|----------------------------------|----------------------|
| [src/ApiGateway](src/ApiGateway) | `ApiGateway` | входящий запрос, вызовы Catalog/Cart (Ocelot, агрегат `/products/{id}/details`) |
| [src/CatalogService](src/CatalogService) | `Catalog.API` | запрос, SQL-команды EF Core (SqlClient), outbox, отправка в Service Bus |
| [src/CartService](src/CartService) | `Cart.API` | запрос, HTTP-вызовы Catalog, команды MongoDB, обработка сообщения из Service Bus |

Для каждого сервиса включены: **трейсы** (ASP.NET Core, HttpClient, Azure SDK `Azure.*`, свои спаны `Shop.Messaging`, SQL Server / MongoDB), **метрики** (ASP.NET Core, HttpClient, `System.Runtime`) и **логи** (`ILogger` → OpenTelemetry logs → таблица `traces`, у каждой записи `operation_Id` = TraceId и scope-поля как custom dimensions). В ресурсе также `service.version`, `service.instance.id` (имя хоста/контейнера) и `deployment.environment`. Запросы `/health` (проверки контейнеров) в трейсы не пишутся.

### Строка подключения

Без строки подключения ничего никуда не отправляется, сервисы работают как раньше (контекст трассировки всё равно передаётся, `X-Trace-Id` возвращается). Строка ищется по ключам `APPLICATIONINSIGHTS_CONNECTION_STRING`, `AzureMonitor:ConnectionString`, `ApplicationInsights:ConnectionString`. В репозиторий она не коммитится.

1. Azure portal → *Create a resource* → *Application Insights* (workspace-based) → *Overview* → скопировать **Connection String**.
2. Задать её:

```powershell
# dotnet run: user-secrets каждого сервиса
dotnet user-secrets set "ApplicationInsights:ConnectionString" "InstrumentationKey=...;IngestionEndpoint=..." --project src/CatalogService/CatalogService.Api
dotnet user-secrets set "ApplicationInsights:ConnectionString" "InstrumentationKey=...;IngestionEndpoint=..." --project src/CartService/CartService.Api
$env:APPLICATIONINSIGHTS_CONNECTION_STRING = "InstrumentationKey=...;IngestionEndpoint=..."   # шлюз (или все три) через переменную окружения

# docker compose: строка в .env (файл в .gitignore), compose передаёт её шлюзу и обоим сервисам
Add-Content .env 'APPLICATIONINSIGHTS_CONNECTION_STRING=InstrumentationKey=...;IngestionEndpoint=...'
podman compose up -d --build --wait
```

Без подписки Azure для локальной отладки: `OTEL_EXPORTER_OTLP_ENDPOINT=http://aspire-dashboard:18889` в `.env` и `podman compose --profile observability up -d --build --wait`, UI на http://localhost:18888.

### Как работает корреляция

Контекст запроса передаётся по стандарту **W3C Trace Context** (`traceparent`/`tracestate`), один `TraceId` = один `operation_Id` в Application Insights на весь путь запроса:

```mermaid
sequenceDiagram
    participant C as Клиент
    participant G as ApiGateway
    participant Cat as Catalog.API
    participant SQL as SQL Server
    participant SB as Service Bus (catalog-events)
    participant Cart as Cart.API
    participant M as MongoDB
    C->>G: PUT /catalog/api/v1/products/1 (traceparent необязателен)
    G->>Cat: PUT /api/v1/products/1 (traceparent: спан шлюза)
    Cat->>SQL: UPDATE Products + INSERT OutboxMessages (TraceParent запроса)
    Cat->>SB: ProductUpdated, ApplicationProperties: traceparent, Diagnostic-Id; CorrelationId = TraceId
    Cat-->>G: 200 (X-Trace-Id)
    G-->>C: 200 (X-Trace-Id, traceresponse)
    SB->>Cart: ProcessMessage (родитель берётся из traceparent / Diagnostic-Id)
    Cart->>M: обновление корзин с товаром
```

* **HTTP (клиент → Gateway → Catalog/Cart, Cart → Catalog).** ASP.NET Core продолжает входящий `traceparent` (или начинает новый трейс), HttpClient записывает контекст своего исходящего спана в запрос. Ocelot передаёт запрос дальше, и сервис видит родителем спан шлюза, а не клиента (проверено тестом `TraceOfTheClient_IsContinuedDownstream_WithTheGatewayAsParent`).
* **Outbox.** Событие сохраняется вместе с товаром и запоминает `TraceParent`/`TraceState` запроса (колонки в `OutboxMessages`, миграция `AddOutboxTraceContext`). Публикация, даже повторная фоновым relay через минуты, идёт в спане `outbox publish ...` с этим родителем, поэтому не теряется связь с исходным запросом.
* **Service Bus.** Публикатор открывает спан `catalog-events publish` (kind Producer) и пишет его контекст в `ApplicationProperties` сообщения: `traceparent`, `tracestate` и `Diagnostic-Id` (его читает Azure SDK), а `CorrelationId` = TraceId. Консьюмер открывает спан `catalog-events process` (kind Consumer) с родителем из сообщения. Трейсинг Azure SDK включён (`Azure.Experimental.EnableActivitySource`), поэтому в трейсе видны и спаны `ServiceBusSender.Send` / `ServiceBusProcessor.ProcessMessage`.
* **Логи.** Каждая запись `ILogger` получает TraceId и SpanId (в Application Insights `operation_Id`/`operation_ParentId`, в консоли контейнера `=> SpanId:..., TraceId:...`). При обработке сообщения в scope лежат `MessageId`, `CorrelationId`, `EventType`, `DeliveryCount`; обработчик Cart логирует `ProductId`, `Version`, `EventId`, а спан получает теги `shop.product.id`, `shop.event.id`.
* **Ответ клиенту.** Каждый ответ всех трёх сервисов (в том числе 4xx/5xx) содержит `X-Trace-Id: <TraceId>` и `traceresponse: 00-<TraceId>-<SpanId>-<flags>`. Этот id клиент или поддержка вставляет в поиск Application Insights.

### Как найти запрос в Application Insights

* **Transaction search**: вставить `X-Trace-Id` из ответа (это `operation_Id`) → открыть **End-to-end transaction details**: дерево Gateway → Catalog → SQL → Service Bus → Cart → MongoDB с длительностями, ошибками и логами каждого шага.
* **Application map**: узлы `ApiGateway`, `Catalog.API`, `Cart.API` и их зависимости (SQL, MongoDB, Service Bus) с количеством вызовов, задержкой и процентом ошибок.
* **Failures / Performance**: медленные и упавшие операции, переход в конкретную транзакцию.
* **Logs (KQL)**, весь путь одного запроса по `operation_Id`:

```kusto
let id = "4bf92f3577b34da6a3ce929d0e0e4736";   // значение X-Trace-Id
union requests, dependencies, traces, exceptions
| where operation_Id == id
| project timestamp, cloud_RoleName, itemType, name, message, duration, success, resultCode,
          MessageId = tostring(customDimensions.MessageId), ProductId = tostring(customDimensions.ProductId)
| order by timestamp asc
```

Все сообщения Service Bus за последний час, которые не удалось обработать:

```kusto
requests
| where timestamp > ago(1h) and cloud_RoleName == "Cart.API" and name has "process" and success == false
| project timestamp, operation_Id, name, MessageId = tostring(customDimensions["messaging.message.id"]), resultCode
```

### Как это закрывает NFR

* **Observability**: по любому запросу видно, через какие сервисы и зависимости он прошёл, сколько занял каждый шаг и где упал (трейсы + логи + метрики, Application map, end-to-end transaction).
* **Serviceability**: у поддержки есть один ключ для расследования, `X-Trace-Id` из ответа; по нему одним запросом находятся все логи всех сервисов, включая асинхронную обработку в Cart через Service Bus и повторы outbox. Телеметрия включается строкой подключения без изменения кода, OpenTelemetry позволяет сменить APM без переписывания сервисов.

Тесты: `Shop.Messaging.Tests/TraceContextTests` (контекст в сообщении, родитель консьюмера из `traceparent` и `Diagnostic-Id`), `Shop.Tests/OutboxTests.Relay_publishes_in_the_trace_of_the_request_that_wrote_the_event`, `ApiGateway.Tests` (`X-Trace-Id`, продолжение трейса через шлюз).

## GraphQL API

Catalog Service, кроме REST, отдаёт GraphQL API (Hot Chocolate 16.8.3). Код: [src/CatalogService/CatalogService.Api/GraphQL](src/CatalogService/CatalogService.Api/GraphQL).

| Где | Адрес |
|-----|-------|
| напрямую (`dotnet run`) | `POST http://localhost:5090/graphql` |
| через шлюз | `POST http://localhost:5000/catalog/graphql` |
| в docker-compose | так же, шлюз `:5000` |

В Development `GET /graphql` в браузере открывает Nitro (IDE для запросов, схема, автодополнение); в остальных окружениях он выключен.

### Операции и роли

Те же политики и тот же токен Keycloak, что у REST API Catalog (`aud` = `catalog-api`, роли из claim `roles`):

| Операция | Что делает | Кто может |
|----------|------------|-----------|
| `categories(skip, take)` | категории по имени, страница | любой валидный токен (`admin`, `Manager`, `StoreCustomer`) |
| `products(categoryId, skip, take)` | товары по имени, фильтр по категории, страница; у товара поле `category` | любой валидный токен |
| `addCategory(input)` | новая категория | только `admin` (политика `AdminOnly`) |
| `updateCategory(input)` | изменить категорию (`expectedVersion` для оптимистичной блокировки) | только `admin` |
| `deleteCategory(id, expectedVersion)` | удалить категорию вместе с её товарами (одна транзакция) | только `admin` |
| `addProduct(input)` | новый товар | только `admin` |
| `updateProduct(input)` | изменить товар (публикует `ProductUpdated` через outbox, как PUT) | только `admin` |
| `deleteProduct(id, expectedVersion)` | удалить товар | только `admin` |

Сам эндпоинт `/graphql` пускает запрос без токена, чтобы ответ был GraphQL-ошибкой, а не голым 401; каждое поле схемы требует токен само (`[Authorize]`). Ошибки:

| `extensions.code` | Когда | В REST было бы |
|-------------------|-------|----------------|
| `AUTH_NOT_AUTHENTICATED` | нет токена, токен поддельный, просрочен или для другого API | 401 |
| `AUTH_NOT_AUTHORIZED` | у пользователя нет роли `admin` для мутации | 403 |
| `VALIDATION_FAILED` | нарушено правило каталога (пустое имя, нет такой категории), отрицательный `skip` | 400 |
| `HC0051` | `take` больше 100 | 400 |
| `NOT_FOUND` | категории или товара нет | 404 |
| `CONFLICT` | например, удаление категории с подкатегориями | 409 |
| `PRECONDITION_FAILED` | `expectedVersion` не совпал с сохранённой версией | 412 |

Мутации идут через те же `ICategoryService` и `IProductService`, что и контроллеры, поэтому правила, проверка версии и интеграционные события (outbox → Service Bus → Cart) совпадают с REST. После мутации сбрасывается кэш REST-списков (тег `catalog-lists`), как после POST/PUT/DELETE.

### Примеры

```graphql
# Товары категории 1, вторая страница по 10, с категорией каждого товара
query {
  products(categoryId: 1, skip: 10, take: 10) {
    totalCount
    pageInfo { hasNextPage hasPreviousPage }
    items { id name price amount category { id name } }
  }
}

query { categories(take: 50) { items { id name parentId } } }

mutation { addCategory(input: { name: "Phones" }) { id name version } }

mutation {
  addProduct(input: { name: "S10", categoryId: 1, price: 499.99, amount: 5, description: "Samsung" }) {
    id version category { name }
  }
}

mutation {
  updateProduct(input: { id: 7, name: "S10e", categoryId: 1, price: 449.99, amount: 5, expectedVersion: 0 }) {
    version
  }
}

mutation { deleteProduct(id: 7) }
mutation { deleteCategory(id: 1) }   # вместе со всеми товарами категории
```

Из PowerShell через шлюз (пользователь `admin` из realm):

```powershell
$token = (Invoke-RestMethod -Method Post http://localhost:8180/realms/restapiplus/protocol/openid-connect/token -Body @{
    grant_type = 'password'; client_id = 'shop-client'; username = 'admin'; password = 'Admin123!'; scope = 'openid' }).access_token
$body = @{ query = '{ products(take: 5) { totalCount items { name category { name } } } }' } | ConvertTo-Json
Invoke-RestMethod -Method Post http://localhost:5000/catalog/graphql -Headers @{ Authorization = "Bearer $token" } -ContentType application/json -Body $body
```

### Производительность: работа с БД

* **1+N решён DataLoader'ом.** Поле `Product.category` не читает категорию само: `CategoryByIdDataLoader` (батч `BatchDataLoader<int, CategoryNode>`) собирает `categoryId` всех товаров запроса и загружает их одним `SELECT ... WHERE Id IN (...)`; одна и та же категория грузится один раз за запрос. Список из любого числа товаров с категориями = **2 SQL-запроса** (страница товаров + категории), без `totalCount`.
* **Проекции.** Запрос строится как `IQueryable` в DTO (`CategoryNode`, `ProductNode`) и сужается `Project(context)` до полей, выбранных клиентом: `{ products { items { name } } }` читает только `Name` (и `CategoryId`, он помечен `IsProjected(true)`, потому что нужен DataLoader'у), без `Description` и прочего. Чтение `AsNoTracking`.
* **Пагинация и фильтр в БД.** Offset-пагинация `skip`/`take`: `ORDER BY Name, Id OFFSET ... FETCH ...` выполняется в SQL Server, фильтр `categoryId` — это `WHERE`. Берётся на одну строку больше, чтобы узнать `hasNextPage` без подсчёта; `COUNT(*)` выполняется только если клиент запросил `totalCount`. Оба запроса асинхронные: стандартный paging middleware Hot Chocolate считает `totalCount` блокирующим `Count()`, поэтому страница строится в [OffsetPage.cs](src/CatalogService/CatalogService.Api/GraphQL/OffsetPage.cs).
* **Лимиты.** `take` по умолчанию 20, максимум 100 (как `pageSize` в REST); глубина запроса не больше 6 (`AddMaxExecutionDepthRule`, introspection не считается); анализ стоимости запросов Hot Chocolate включён по умолчанию.
* **DbContext.** Корневые поля GraphQL выполняются параллельно, поэтому `CatalogDbContext` зарегистрирован через `AddDbContextFactory`: каждое поле и каждый батч DataLoader'а получают свой контекст (`RegisterDbContextFactory`). Репозитории REST по-прежнему получают scoped-контекст.

### Тесты

[tests/CatalogService.IntegrationTests/GraphQL](tests/CatalogService.IntegrationTests/GraphQL), на реальном API (`WebApplicationFactory`) и временной базе SQL Server:

* `CatalogGraphQLTests` — списки, фильтр по категории, пагинация (`skip`/`take`, `pageInfo`, `totalCount`), отказ при `take` > 100 (`HC0051`), все мутации, удаление категории вместе с товарами, коды ошибок, сброс кэша REST-списка после мутации.
* `CatalogGraphQLAuthorizationTests` — чтение без токена → `AUTH_NOT_AUTHENTICATED`, чтение для каждой роли, все шесть мутаций без токена → `AUTH_NOT_AUTHENTICATED`, от `Manager` и `StoreCustomer` → `AUTH_NOT_AUTHORIZED` и данные не меняются, поддельный токен.
* `CatalogGraphQLPerformanceTests` — перехватчик EF Core считает SQL-команды: 12 товаров из 4 категорий = 2 запроса (категории одним `IN`), в SELECT только выбранные столбцы и `OFFSET/FETCH`, `COUNT` только при `totalCount`, ни одной блокирующей команды, параллельные корневые поля не делят контекст.
* `CatalogApiPublishingTests.UpdateProductThroughGraphQL_PublishesProductUpdated_AsThePutDoes` — мутация публикует то же событие, что PUT.
* `ApiGatewayTests.CatalogGraphQLRoute_PassesTheQueryAndTokenToTheCatalog` — маршрут шлюза.

## Что намеренно упрощено

* MongoDB в контейнере работает без аутентификации и доступна только с этого компьютера (`127.0.0.1`), в production нужны учётные записи и TLS. Проверка цены по каталогу включается настройкой `Catalog:BaseUrl`, по умолчанию корзина доверяет данным клиента (подробности в README сервиса).
* Хранилища модулей `Shop.*` в памяти, кроме Ordering: заказы и их outbox лежат во встроенной LiteDB (`App_Data/ordering.db`). В реальной системе у каждого модуля свой `DbContext` и своя схема в SQL Server. Catalog Service, в отличие от них, работает с настоящей SQL Server базой.
* У Catalog Service нет UI и нет аутентификации: API открыт. Её добавляют в хосте `CatalogService.Api`, слои под ним не меняются.
* Шина событий по умолчанию синхронная и внутрипроцессная, Azure Service Bus включается настройкой. У Catalog и Cart Service он включён в режиме разработки (`appsettings.Development.json`): без брокера изменения товаров до корзин не доходят. Ordering пишет события через transactional outbox ([docs/en/07-outbox.md](docs/en/07-outbox.md)), Warehouse и Reporting пока публикуют напрямую, обработчики идемпотентны.

### Identity Management System (Keycloak)

```powershell
docker compose up -d keycloak        # http://localhost:8180, консоль администратора /admin (admin / admin)
./deploy/keycloak/demo.ps1           # токен менеджера: выдача, проверка, refresh, отзыв
./deploy/keycloak/demo.ps1 -User customer -Password 'Customer123!'
```

| Роль | Права | Тестовый пользователь |
|------|-------|-----------------------|
| `admin` | включает `Manager`; единственная роль, которой Catalog разрешает POST / PUT / DELETE | `admin` / `Admin123!` |
| `Manager` | `Read`, `Create`, `Update`, `Delete` | `manager` / `Manager123!` |
| `StoreCustomer` | `Read` | `customer` / `Customer123!` |

Проверка ролей на запущенных Catalog (5090) и Cart (5100, с `Catalog__BaseUrl=http://localhost:5090/`): `./deploy/keycloak/demo-authorization.ps1`. Без токена API отвечают 401, открыты только `/openapi/*` и `/scalar`.

Запросы для получения, проверки, обновления и отзыва токена: [deploy/keycloak/keycloak.http](deploy/keycloak/keycloak.http). Запуск через `podman run` без compose и подробное описание: [docs/en/09-identity.md](docs/en/09-identity.md). Пароли и секреты в realm-файле только для локальной разработки.

### Shop API через Azure Service Bus (локальный эмулятор)

По умолчанию события ходят внутри процесса, брокер не нужен. Чтобы пустить их через Service Bus без подписки Azure:

```powershell
Copy-Item .env.example .env          # задать MSSQL_SA_PASSWORD
docker compose up -d servicebus-emulator   # эмулятор Service Bus + SQL Server, готов, когда http://localhost:5300/health = healthy
dotnet user-secrets set "Messaging:AzureServiceBus:ConnectionString" "Endpoint=sb://localhost;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;" --project src/Shop.Api
dotnet run --project src/Shop.Api --launch-profile http-servicebus
```

Строки подключения хранятся только в user-secrets или переменных окружения. В Azure используется `FullyQualifiedNamespace` и managed identity, без ключей. Подробности: [docs/en/06-messaging.md](docs/en/06-messaging.md).
