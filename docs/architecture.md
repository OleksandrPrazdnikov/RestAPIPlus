# Анализ архитектуры и целевое решение

Исходные данные: схема `arch-hometask.jpg`. На ней четыре приложения (Warehouse WinForms, BackOffice MVC, Online Shop MVC, Mobile App Service API), у каждого свои Authentication, BLL и DAL. Все они работают с одной общей SQL-базой, и её же напрямую читает сторонний сервис отчётности. Публичные точки входа только Web UI и API, остальное в приватной сети.

## 1. Текущая архитектура

```mermaid
flowchart LR
    subgraph Public[Public Network]
        CA[Couriers App]
        CU[Customers App]
        Browser[Браузеры клиентов и сотрудников]
    end
    subgraph Private[Private Network]
        WH[Warehouse App<br/>WinForms<br/>Auth + BLL + DAL]
        BO[BackOffice<br/>ASP.NET MVC<br/>Auth + BLL + DAL]
        OS[Online Shop<br/>ASP.NET MVC<br/>Auth + BLL + DAL]
        MAS[Mobile App Service API<br/>Auth + BLL + DAL]
        DB[(Общая SQL Database)]
        REP[3rd Party Reporting]
    end
    Browser --> BO & OS
    CA & CU --> MAS
    WH & BO & OS & MAS --> DB
    REP --> DB
```

## 2. Найденные проблемы

| # | Проблема | Последствия |
|---|----------|-------------|
| 1 | **Общая база как способ интеграции.** Четыре приложения и внешний сервис читают и пишут одни и те же таблицы. | Любое изменение схемы ломает соседей, нельзя релизить приложения независимо. Нет владельца данных, бизнес-инварианты (остатки, статусы заказов) никто не гарантирует. Блокировки и конкуренция за ресурсы БД. |
| 2 | **Четыре реализации аутентификации.** | Разные хранилища пользователей и паролей, нет SSO, сотрудник с ролями склада и бэк-офиса заводится дважды. Политики паролей, блокировки, MFA и аудит расходятся. Безопасность определяется самой слабой реализацией. |
| 3 | **Дублирование BLL и DAL.** Правила заказа, цены и остатков реализованы в каждом приложении отдельно. | Расхождение логики (магазин разрешает заказ, которого склад не может выполнить), ошибки исправляются в одном месте и остаются в трёх других, высокая стоимость изменений. |
| 4 | **WinForms-клиент ходит в БД напрямую.** | Строка подключения с правами записи лежит на рабочих станциях, БД открыта для всей сети склада. Нельзя централизованно обновить логику без переустановки клиента, нет единого аудита. |
| 5 | **Сторонняя отчётность читает рабочую БД.** | Тяжёлые аналитические запросы нагружают OLTP и мешают продажам. Внешний поставщик получает доступ ко всем данным, включая персональные. Схема БД становится публичным контрактом, который нельзя менять. |
| 6 | **Нет асинхронного взаимодействия.** Магазин, бэк-офис и склад узнают о новых заказах опросом таблиц. | Задержки, гонки (два заказа резервируют последний товар), сложно добавить новых потребителей событий. |
| 7 | **Единая точка отказа и масштабирования.** | Падение или обслуживание БД останавливает всё: склад, магазин, курьеров. Масштабировать можно только вертикально. |
| 8 | **Публичные Web UI и API без общего периметра.** | Нет единой точки для TLS, WAF, rate limiting, CORS и версионирования API, каждое приложение защищается по-своему. |
| 9 | **Нет сквозной наблюдаемости.** | Невозможно проследить заказ от мобильного приложения до склада по логам и трассам. |

## 3. Целевая архитектура

Принципы:

* **Единый Identity Provider** (Keycloak, Microsoft Entra ID или Duende IdentityServer) по OpenID Connect / OAuth 2.0. Все клиенты получают токены там, сервисы только проверяют JWT и роли (`customer`, `courier`, `backoffice`, `warehouse`, `reporting`).
* **Бэкенд разбит по бизнес-контекстам**: Catalog, Ordering, Warehouse (склад и доставка), Reporting. Каждый контекст владеет своими данными (отдельная схема или база), чужие таблицы не читает.
* **Клиенты больше не содержат BLL и DAL.** WinForms, MVC-сайты и мобильные приложения работают только через API. Сайты становятся тонкими (MVC/Razor или SPA + BFF).
* **API Gateway / BFF** в DMZ: TLS, WAF, rate limiting, маршрутизация, единая точка для внешних клиентов.
* **Интеграция между контекстами через события** (`OrderPlaced`, `StockReserved`, `OrderConfirmed`, `OrderCancelled`, `ShipmentDelivered`) через брокер с transactional outbox. Синхронные вызовы только для запросов (цена товара из каталога).
* **Отчётность отделена от OLTP**: read model / хранилище данных, наполняемое событиями или CDC. Сторонний сервис получает только нужное ему представление (отдельная БД, read-only реплика или Reporting API), без персональных данных.

```mermaid
flowchart LR
    subgraph Public[Public Network]
        CA[Couriers App]
        CU[Customers App]
        WEB[Online Shop UI]
    end
    subgraph DMZ
        GW[API Gateway / BFF<br/>TLS, WAF, rate limiting]
    end
    subgraph Private[Private Network]
        IDP[Identity Provider<br/>OIDC / OAuth2]
        BOUI[BackOffice UI]
        WHUI[Warehouse App<br/>WinForms, только UI]
        subgraph Backend[Shop backend]
            CAT[Catalog]
            ORD[Ordering]
            WHS[Warehouse<br/>склад и доставка]
            RPT[Reporting<br/>read model]
        end
        BUS{{Message broker<br/>+ outbox}}
        DBC[(Catalog DB)]
        DBO[(Ordering DB)]
        DBW[(Warehouse DB)]
        DWH[(Reporting DB / DWH)]
        EXT[3rd Party Reporting]
    end
    CA & CU & WEB --> GW
    GW --> CAT & ORD & WHS
    BOUI --> ORD & CAT
    WHUI --> WHS
    CA & CU & WEB & BOUI & WHUI -. токены .-> IDP
    CAT --- DBC
    ORD --- DBO
    WHS --- DBW
    ORD <--> BUS
    WHS <--> BUS
    BUS --> RPT
    RPT --- DWH
    EXT --> DWH
```

Поток заказа:

```mermaid
sequenceDiagram
    participant C as Customer (Shop / App)
    participant O as Ordering
    participant W as Warehouse
    participant B as BackOffice
    participant K as Courier App
    participant R as Reporting
    C->>O: POST /api/orders
    O-->>W: OrderPlaced
    W-->>O: StockReserved / StockReservationFailed
    B->>O: POST /api/backoffice/orders/{id}/confirm
    O-->>W: OrderConfirmed (списание, создание отгрузки)
    O-->>R: OrderConfirmed (выручка)
    K->>W: pickup, deliver
    W-->>O: ShipmentDelivered
    W-->>R: ShipmentDelivered
```

## 4. Почему модульный монолит, а не сразу микросервисы

Для команды, у которой сейчас одна база и четыре копии логики, разумный первый шаг это **модульный монолит**: один развёртываемый бэкенд, внутри жёсткие границы модулей (отдельные сборки, `internal` типы, только события и контракты между ними, своя схема данных у каждого модуля). Это убирает дублирование и общую базу без операционной сложности распределённой системы. Шина событий спрятана за `IEventBus`, поэтому модуль, которому нужно независимое масштабирование (например, Ordering под нагрузкой распродаж), выносится в отдельный сервис заменой реализации шины на брокер, без переписывания логики.

## 5. План миграции (Strangler Fig)

1. Развернуть Identity Provider, перенести пользователей, подключить все четыре приложения к SSO. Старые механизмы аутентификации отключить.
2. Поднять новый бэкенд рядом со старой БД. Первым перевести Mobile App Service (он уже API): его BLL/DAL заменяются вызовами нового API.
3. Перевести Online Shop и BackOffice на API, удалить их BLL/DAL.
4. Перевести WinForms-клиент склада на HTTP API, убрать строку подключения к БД с рабочих станций.
5. Разделить схему БД по модулям (сначала отдельные схемы и права, затем, при необходимости, отдельные базы). Интеграцию по таблицам заменить событиями с outbox.
6. Отдать стороннему сервису отчётности отдельную базу или Reporting API, закрыть ему доступ к рабочей БД.
7. По метрикам выносить отдельные модули в сервисы, добавить брокер (RabbitMQ / Azure Service Bus), API Gateway (YARP / Azure API Management), OpenTelemetry.
