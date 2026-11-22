# 5. Migration plan and improvements

## Migration plan

A big-bang rewrite is risky: the shop must keep selling while the architecture changes. The plan uses the **Strangler Fig** pattern: the new back end grows next to the old system and takes over one piece at a time, and every step can be released on its own.

![Migration roadmap](images/migration-roadmap.svg)

*Figure 8. Seven steps from the current to the target architecture.*

| Step | What happens | Problem solved | Why in this order |
|------|--------------|----------------|-------------------|
| 1. Single sign-on | Deploy the identity provider, migrate users, switch all four apps to it, remove the old login code | 2 | Biggest security win, and the new API needs tokens anyway |
| 2. Mobile API first | The Mobile App Service forwards to the new back end instead of using its own BLL/DAL | 3 | It is already an API, so it is the easiest client to move |
| 3. Web apps | Online Shop and BackOffice call the API; their BLL and DAL are deleted | 3 | Removes two more copies of the business logic |
| 4. Warehouse app | WinForms calls the HTTP API; database credentials are removed from workstations | 4 | Needs a desktop release, so it goes after the web apps are stable |
| 5. Split the data | Give each module its own schema and permissions, then its own database where needed; replace table sharing with events and an outbox | 1, 6, 7 | Safe only when no client touches the database directly |
| 6. Isolate reporting | The 3rd-party service gets a reporting database or API and loses access to production | 5 | The reporting database is built from the events added in step 5 |
| 7. Scale out | Extract modules that need independent scaling, add a broker, an API gateway and OpenTelemetry | 7, 8, 9 | Done by need, based on real load measurements |

## Suggested improvements to the code

The skeleton shows the architecture; these are the next steps to make it production-ready, most important first.

1. **Real persistence.** Replace the in-memory stores with EF Core, one `DbContext` and one SQL schema per module. Add optimistic concurrency (`rowversion`) on `Order` so two back-office users cannot confirm and reject the same order at the same time.
2. **Reliable messaging.** Azure Service Bus is now available as the event transport ([6. Message broker](06-messaging.md)); Ordering publishes through a [transactional outbox](07-outbox.md); Warehouse and Reporting follow when they get a database. The handlers are already idempotent, so at-least-once delivery is safe.
3. **Observability.** Add OpenTelemetry tracing and metrics, and pass a correlation id through events, so one order can be followed across all modules.
4. **Request validation.** Move input checks into validators (FluentValidation or the built-in .NET 10 minimal API validation) so the API returns all field errors at once.
5. **Identity provider integration.** Connect Keycloak or Entra ID and map their role claims (for example Keycloak's `realm_access.roles`) to ASP.NET Core roles with a claims transformation.
6. **API versioning.** Add `/v1` versioning. Mobile apps update slowly, so old versions must keep working for a while.
7. **More tests.** Add a concurrency test for two orders racing for the last item, contract tests for events, and architecture tests (for example NetArchTest) that fail the build if one module references another.
8. **Gateway and resilience.** Put YARP or Azure API Management in front of the API, and add timeouts and retries (`Microsoft.Extensions.Http.Resilience`) for calls between services after extraction.
9. **Caching.** Cache the product catalog (output caching or `HybridCache`), because it is read on every page and changes rarely.

---

Previous: [4. Code walkthrough](04-code-walkthrough.md) · Next: [6. Message broker](06-messaging.md)
