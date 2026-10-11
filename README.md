# RestAPIPlus

Решение домашнего задания по архитектуре (`arch-hometask.jpg`): анализ текущей системы (Warehouse WinForms, BackOffice, Online Shop, Mobile App Service, общая SQL-база, сторонняя отчётность) и каркас целевого бэкенда.

* Анализ проблем, целевая схема и план миграции: [docs/architecture.md](docs/architecture.md)
* English documentation with diagrams: [docs/en/README.md](docs/en/README.md), всё одним файлом: [docs/en/architecture-homework.pdf](docs/en/architecture-homework.pdf)
* Код: модульный монолит на .NET 10, который заменяет четыре копии Authentication/BLL/DAL одним API.

## Структура

```
src/
  Shop.BuildingBlocks/   IModule, IEventBus (in-process), роли, обработка доменных ошибок -> ProblemDetails
  Shop.Contracts/        интеграционные события и контракт каталога, единственное, что модули знают друг о друге
  Modules/
    Shop.Catalog/        товары и цены (Online Shop, BackOffice)
    Shop.Ordering/       заказы: размещение (клиенты), подтверждение и отклонение (BackOffice)
    Shop.Warehouse/      остатки, резервирование, отгрузки, API для курьеров и WinForms-клиента склада
    Shop.Reporting/      read model продаж из событий, для стороннего сервиса отчётности
  Shop.Api/              хост: JWT от единого IdP, политики по ролям, rate limiting, OpenAPI, health checks
tests/
  Shop.Tests/            юнит-тесты агрегата Order и сквозные тесты API через WebApplicationFactory
```

## Эндпоинты

| Клиент | Роль | Эндпоинты |
|--------|------|-----------|
| Online Shop, Customers App | `customer` | `GET /api/catalog/products` (анонимно), `POST /api/orders`, `GET /api/orders`, `GET /api/orders/{id}` |
| BackOffice | `backoffice` | `GET /api/backoffice/orders?status=`, `POST /api/backoffice/orders/{id}/confirm`, `.../reject`, `POST /api/catalog/products` |
| Warehouse App | `warehouse` | `GET /api/warehouse/stock`, `POST /api/warehouse/stock/{productId}/receipts`, `GET /api/warehouse/shipments` |
| Couriers App | `courier` | `GET /api/courier/shipments`, `POST /api/courier/shipments/{id}/pickup`, `.../deliver` |
| 3rd Party Reporting | `reporting` | `GET /api/reports/sales?from=&to=` |

## Запуск

```bash
dotnet test
```

```bash
dotnet run --project src/Shop.Api --launch-profile http
```

Токены для локальной проверки выдаёт `dotnet user-jwts`, примеры запросов лежат в [src/Shop.Api/Shop.Api.http](src/Shop.Api/Shop.Api.http):

```bash
dotnet user-jwts create --project src/Shop.Api --name alice --role customer --audience http://localhost:5080
```

OpenAPI-описание в режиме разработки: `http://localhost:5080/openapi/v1.json`. В production адрес IdP задаётся в `appsettings.Production.json` (`Authentication:Schemes:Bearer:Authority`).

## Что намеренно упрощено

* Хранилища модулей в памяти. В реальной системе у каждого модуля свой `DbContext` и своя схема в SQL Server.
* Шина событий синхронная и внутрипроцессная. При выделении модуля в сервис она меняется на брокер с transactional outbox, обработчики уже идемпотентны.
