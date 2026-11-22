"""Generates the SVG diagrams used in docs/en. Run: python docs/tools/diagrams.py"""
import html
import os

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "en", "images")

KINDS = {
    "client": ("#dbeafe", "#2563eb"),
    "module": ("#dcfce7", "#16a34a"),
    "data": ("#fef3c7", "#d97706"),
    "infra": ("#ede9fe", "#7c3aed"),
    "ext": ("#f3f4f6", "#6b7280"),
    "bad": ("#fee2e2", "#dc2626"),
    "zone": ("#f9fafb", "#9ca3af"),
}
ARROW_COLORS = ["#4b5563", "#dc2626", "#7c3aed", "#16a34a", "#2563eb", "#9ca3af"]
FONT = "Segoe UI, Helvetica, Arial, sans-serif"


class Svg:
    def __init__(self, width, height, title):
        self.width, self.height, self.title = width, height, title
        self.parts = []

    def add(self, s):
        self.parts.append(s)

    def rect(self, x, y, w, h, kind="ext", rx=8, dash=False, sw=1.5):
        fill, stroke = KINDS[kind]
        d = ' stroke-dasharray="6 4"' if dash else ""
        self.add(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{rx}" fill="{fill}" stroke="{stroke}" stroke-width="{sw}"{d}/>')

    def text(self, x, y, t, size=13, weight="normal", anchor="middle", color="#111827", italic=False):
        st = ' font-style="italic"' if italic else ""
        self.add(f'<text x="{x}" y="{y}" font-size="{size}" font-weight="{weight}" text-anchor="{anchor}" fill="{color}"{st}>{html.escape(t)}</text>')

    def title_text(self, t, sub=None):
        self.text(20, 30, t, 18, "700", "start")
        if sub:
            self.text(20, 50, sub, 12, anchor="start", color="#4b5563")

    def box(self, x, y, w, h, kind, title, sub=(), size=14, dash=False):
        self.rect(x, y, w, h, kind, dash=dash)
        lh = size * 1.3
        n = 1 + len(sub)
        top = y + h / 2 - lh * (n - 1) / 2 + size * 0.35
        self.text(x + w / 2, top, title, size, "600")
        for i, t in enumerate(sub):
            self.text(x + w / 2, top + (i + 1) * lh, t, size - 2, color="#374151")

    def layered(self, x, y, w, title, rows, kind="client", bad_rows=()):
        hh, rh = 28, 24
        h = hh + rh * len(rows)
        _, stroke = KINDS[kind]
        self.rect(x, y, w, h, kind)
        self.text(x + w / 2, y + 19, title, 13, "600")
        for i, r in enumerate(rows):
            ry = y + hh + i * rh
            if i in bad_rows:
                self.add(f'<rect x="{x + 1}" y="{ry}" width="{w - 2}" height="{rh}" fill="#fee2e2"/>')
            self.add(f'<line x1="{x}" y1="{ry}" x2="{x + w}" y2="{ry}" stroke="{stroke}" stroke-width="1"/>')
            self.text(x + 10, ry + 16, r, 12, anchor="start", color="#991b1b" if i in bad_rows else "#1f2937")
        return h

    def cylinder(self, x, y, w, h, title, sub=(), kind="data"):
        fill, stroke = KINDS[kind]
        ry = 10
        self.add(f'<path d="M{x},{y + ry} L{x},{y + h - ry} A{w / 2},{ry} 0 0 0 {x + w},{y + h - ry} L{x + w},{y + ry}" fill="{fill}" stroke="{stroke}" stroke-width="1.5"/>')
        self.add(f'<ellipse cx="{x + w / 2}" cy="{y + ry}" rx="{w / 2}" ry="{ry}" fill="{fill}" stroke="{stroke}" stroke-width="1.5"/>')
        cy = y + h / 2 + 8 - 8 * len(sub)
        self.text(x + w / 2, cy, title, 13, "600")
        for i, t in enumerate(sub):
            self.text(x + w / 2, cy + 16 * (i + 1), t, 11, color="#374151")

    def arrow(self, pts, color="#4b5563", dash=False, label=None, at=None, both=False, sw=1.6, label_color=None):
        d = " ".join(("M" if i == 0 else "L") + f"{x},{y}" for i, (x, y) in enumerate(pts))
        mid = "a" + color[1:]
        dash_attr = ' stroke-dasharray="6 4"' if dash else ""
        start = f' marker-start="url(#s{color[1:]})"' if both else ""
        self.add(f'<path d="{d}" fill="none" stroke="{color}" stroke-width="{sw}"{dash_attr} marker-end="url(#{mid})"{start}/>')
        if label:
            lx, ly = at if at else ((pts[0][0] + pts[-1][0]) / 2, (pts[0][1] + pts[-1][1]) / 2)
            self.label(lx, ly, label, label_color or color)

    def label(self, x, y, t, color="#374151", size=11):
        w = len(t) * size * 0.56 + 8
        self.add(f'<rect x="{x - w / 2}" y="{y - size + 1}" width="{w}" height="{size + 5}" rx="3" fill="#ffffff" fill-opacity="0.92"/>')
        self.text(x, y + 2, t, size, color=color)

    def badge(self, x, y, n):
        self.add(f'<circle cx="{x}" cy="{y}" r="11" fill="#dc2626" stroke="#ffffff" stroke-width="2"/>')
        self.text(x, y + 4.5, str(n), 12, "700", color="#ffffff")

    def zone(self, x, y, w, h, name):
        self.rect(x, y, w, h, "zone", rx=10, dash=True, sw=1.2)
        self.text(x + 12, y + 20, name, 12, "600", "start", "#6b7280")

    def save(self, name):
        markers = []
        for c in ARROW_COLORS:
            markers.append(f'<marker id="a{c[1:]}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" orient="auto-start-reverse"><path d="M0,0 L10,5 L0,10 z" fill="{c}"/></marker>')
            markers.append(f'<marker id="s{c[1:]}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="8" markerHeight="8" orient="auto-start-reverse"><path d="M0,0 L10,5 L0,10 z" fill="{c}"/></marker>')
        svg = (
            f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {self.width} {self.height}" width="{self.width}" height="{self.height}" font-family="{FONT}">'
            f"<title>{html.escape(self.title)}</title><defs>{''.join(markers)}</defs>"
            f'<rect width="100%" height="100%" fill="#ffffff"/>' + "".join(self.parts) + "</svg>"
        )
        with open(os.path.join(OUT, name), "w", encoding="utf-8") as f:
            f.write(svg)


GRAY, RED, PURPLE, GREEN, BLUE, LIGHT = ARROW_COLORS


def current_architecture():
    s = Svg(1000, 790, "Current architecture and its problems")
    s.title_text("Current architecture: where the problems are", "Red rows and numbered markers point to the problems listed below")
    s.zone(10, 65, 980, 420, "Private network")
    s.zone(10, 500, 980, 100, "Public network")

    rows = ["UI", "Authentication", "Business Logic Layer (BLL)", "Data Access Layer (DAL)"]
    apps = [
        (30, 95, "Warehouse App (WinForms)", "Desktop UI (WinForms)"),
        (30, 225, "BackOffice (ASP.NET MVC)", "Web UI (public)"),
        (30, 355, "Online Shop (ASP.NET MVC)", "Web UI (public)"),
        (740, 330, "Mobile App Service", "API (public)"),
    ]
    for x, y, title, ui in apps:
        s.layered(x, y, 230, title, [ui] + rows[1:], bad_rows=(1, 2, 3))
        s.badge(x + 214, y + 28 + 24 + 12, 2)
        s.badge(x + 214, y + 28 + 48 + 12, 3)
        s.badge(x + 214, y + 28 + 72 + 12, 3)

    s.cylinder(420, 200, 160, 130, "SQL Database", ["one shared schema", "for everyone"], kind="bad")
    s.badge(575, 210, 1)
    s.badge(425, 210, 7)
    s.box(740, 95, 230, 70, "ext", "3rd Party Reporting", ["queries production tables"])

    s.arrow([(260, 157), (380, 157), (380, 230), (420, 230)], RED, label="direct SQL from desktops", at=(320, 147))
    s.badge(380, 192, 4)
    s.arrow([(260, 287), (420, 265)], GRAY)
    s.arrow([(260, 417), (380, 417), (380, 300), (420, 300)], GRAY)
    s.arrow([(740, 392), (630, 392), (630, 300), (580, 300)], GRAY)
    s.arrow([(740, 130), (630, 130), (630, 230), (580, 230)], RED, label="heavy reports on OLTP", at=(680, 120))
    s.badge(630, 180, 5)
    s.label(500, 352, "apps poll each other's tables", "#991b1b")
    s.badge(500, 375, 6)

    s.box(30, 530, 230, 55, "ext", "Web browsers", ["customers and staff"])
    s.box(700, 530, 130, 55, "client", "Couriers App")
    s.box(850, 530, 130, 55, "client", "Customers App")
    s.arrow([(145, 530), (145, 479)], GRAY)
    s.arrow([(765, 530), (765, 454)], GRAY)
    s.arrow([(915, 530), (915, 454)], GRAY)
    s.badge(170, 505, 8)
    s.badge(840, 505, 8)

    problems = [
        "Shared database is the integration layer",
        "Authentication implemented four times",
        "Business logic and data access duplicated",
        "Desktop client connects to the database directly",
        "3rd-party reporting queries the production database",
        "Integration by polling tables, no events",
        "Database is a single point of failure",
        "Public endpoints without a common gateway / WAF",
        "No end-to-end monitoring or tracing",
    ]
    s.text(20, 635, "Problems", 15, "700", "start")
    for i, p in enumerate(problems):
        col, row = divmod(i, 5)
        x, y = 40 + col * 480, 665 + row * 24
        s.badge(x, y - 4, i + 1)
        s.text(x + 20, y, p, 13, anchor="start")
    s.save("current-architecture-problems.svg")


def target_architecture():
    s = Svg(1100, 830, "Target architecture")
    s.title_text("Target architecture", "One backend split into modules that own their data; every client goes through the API and one identity provider")
    s.zone(10, 65, 1080, 505, "Private network")
    s.zone(10, 585, 1080, 75, "DMZ")
    s.zone(10, 675, 1080, 130, "Public network")

    s.rect(230, 160, 640, 245, "zone", rx=12, sw=1.5)
    s.text(550, 182, "Shop backend: one deployable, four modules (.NET)", 13, "700")
    s.box(250, 195, 600, 32, "infra", "Integration events: OrderPlaced · StockReserved · OrderConfirmed · OrderCancelled · ShipmentDelivered", size=12)
    modules = [
        (320, "Catalog", ["products, prices"]),
        (480, "Ordering", ["orders, statuses"]),
        (640, "Warehouse", ["stock, shipments"]),
        (800, "Reporting", ["sales read model"]),
    ]
    dbs = ["Catalog DB", "Ordering DB", "Warehouse DB", "Reporting DB"]
    for (cx, name, sub), db in zip(modules, dbs):
        s.arrow([(cx, 285), (cx, 229)], PURPLE, both=True, sw=1.3)
        s.box(cx - 70, 285, 140, 70, "module", name, sub)
        s.cylinder(cx - 55, 445, 110, 80, db, ["owned by", name] if name != "Reporting" else ["fed by events"])
        s.arrow([(cx, 355), (cx, 445)], GREEN, both=True, sw=1.3)
    s.label(400, 375, "query: price", "#374151")
    s.arrow([(410, 320), (392, 320)], GRAY, sw=1.2)

    s.box(20, 240, 190, 60, "client", "BackOffice UI", ["staff, no own BLL/DAL"], size=13)
    s.box(20, 320, 190, 60, "client", "Warehouse App", ["WinForms, UI only"], size=13)
    s.arrow([(210, 270), (230, 270)], BLUE)
    s.arrow([(210, 350), (230, 350)], BLUE)

    s.box(890, 80, 190, 75, "infra", "Identity Provider", ["OpenID Connect, SSO", "Keycloak / Entra ID"], size=13)
    s.arrow([(840, 160), (840, 117), (890, 117)], PURPLE, dash=True, label="JWT keys", at=(855, 105))
    s.label(985, 172, "every client signs in here", "#6d28d9")

    s.box(890, 450, 190, 70, "ext", "3rd Party Reporting", ["read-only, no personal data"], size=13)
    s.arrow([(890, 485), (855, 485)], GRAY)

    s.box(250, 597, 600, 52, "infra", "API Gateway / BFF", ["TLS · WAF · rate limiting · routing · API versions"], size=13)
    s.arrow([(560, 597), (560, 405)], BLUE, label="HTTPS + JWT", at=(560, 560))

    s.box(250, 710, 170, 60, "client", "Customers App", ["mobile"], size=13)
    s.box(465, 710, 170, 60, "client", "Couriers App", ["mobile"], size=13)
    s.box(680, 710, 170, 60, "client", "Online Shop", ["web UI"], size=13)
    for cx in (335, 550, 765):
        s.arrow([(cx, 710), (cx, 649)], BLUE)
    s.save("target-architecture.svg")


def order_flow():
    s = Svg(1060, 700, "Order flow")
    s.title_text("Order flow across the modules", "Solid arrows are HTTP calls, purple dashed arrows are integration events")
    actors = [
        (100, "Customer", "Shop / app", "client"),
        (270, "BackOffice", "staff", "client"),
        (440, "Ordering", "module", "module"),
        (610, "Warehouse", "module", "module"),
        (780, "Courier", "mobile app", "client"),
        (950, "Reporting", "module", "module"),
    ]
    for x, name, sub, kind in actors:
        s.box(x - 70, 70, 140, 50, kind, name, [sub], size=13)
        s.add(f'<line x1="{x}" y1="120" x2="{x}" y2="680" stroke="#d1d5db" stroke-width="1.5" stroke-dasharray="4 4"/>')
    pos = {a[1]: a[0] for a in actors}
    msgs = [
        ("Customer", "Ordering", "POST /api/orders", False),
        ("Ordering", "Warehouse", "OrderPlaced", True),
        ("Warehouse", "Ordering", "StockReserved (or StockReservationFailed)", True),
        ("Ordering", "Customer", "201 Created, status Reserved", None),
        ("BackOffice", "Ordering", "POST /api/backoffice/orders/{id}/confirm", False),
        ("Ordering", "Warehouse", "OrderConfirmed: stock taken, shipment created", True),
        ("Ordering", "Reporting", "OrderConfirmed: revenue", True),
        ("Courier", "Warehouse", "POST /api/courier/shipments/{id}/pickup", False),
        ("Courier", "Warehouse", "POST /api/courier/shipments/{id}/deliver", False),
        ("Warehouse", "Ordering", "ShipmentDelivered: order Delivered", True),
        ("Warehouse", "Reporting", "ShipmentDelivered", True),
    ]
    y = 160
    for i, (a, b, text, event) in enumerate(msgs):
        x1, x2 = pos[a], pos[b]
        direction = 1 if x2 > x1 else -1
        color = PURPLE if event else (LIGHT if event is None else GRAY)
        s.arrow([(x1 + 4 * direction, y), (x2 - 4 * direction, y)], color, dash=event is not False)
        s.label((x1 + x2) / 2, y - 7, text, "#5b21b6" if event else "#1f2937", 11.5)
        s.badge(30, y, i + 1)
        y += 47
    s.save("order-flow.svg")


def order_states():
    s = Svg(960, 340, "Order state machine")
    s.title_text("Order status rules (Order aggregate)", "Any other transition is rejected with 409 Conflict")
    states = [(60, "Placed"), (300, "Reserved"), (540, "Confirmed"), (780, "Delivered")]
    for x, name in states:
        s.box(x, 100, 120, 56, "module", name)
    s.add('<circle cx="30" cy="128" r="9" fill="#111827"/>')
    s.arrow([(39, 128), (60, 128)], GRAY)
    s.box(300, 245, 120, 56, "bad", "Cancelled")
    s.arrow([(180, 128), (300, 128)], GRAY, label="StockReserved", at=(240, 116))
    s.arrow([(420, 128), (540, 128)], GRAY, label="BackOffice confirm", at=(480, 116))
    s.arrow([(660, 128), (780, 128)], GRAY, label="ShipmentDelivered", at=(720, 116))
    s.arrow([(120, 156), (120, 273), (300, 273)], RED, label="StockReservationFailed", at=(200, 262))
    s.arrow([(360, 156), (360, 245)], RED, label="BackOffice reject", at=(412, 205))
    s.text(560, 250, "After confirmation the order can no longer be", 12, anchor="start", color="#4b5563")
    s.text(560, 268, "cancelled: goods are already taken off the shelf.", 12, anchor="start", color="#4b5563")
    s.text(560, 286, "Cancelling releases the stock reservation.", 12, anchor="start", color="#4b5563")
    s.save("order-states.svg")


def solution_structure():
    s = Svg(920, 500, "Solution structure")
    s.title_text("Solution structure and allowed references", "Modules reference only Shop.Contracts, never each other")
    s.box(340, 75, 240, 62, "infra", "Shop.Api", ["host: auth, rate limiting, OpenAPI"], size=14)
    s.box(720, 75, 180, 62, "ext", "Shop.Tests", ["unit + API tests"], size=14)
    s.arrow([(720, 106), (580, 106)], GRAY, label="tests via HTTP", at=(650, 96))
    modules = [(30, "Shop.Catalog", "products, prices"), (250, "Shop.Ordering", "orders, back office"),
               (470, "Shop.Warehouse", "stock, couriers"), (690, "Shop.Reporting", "sales read model")]
    for x, name, sub in modules:
        s.box(x, 195, 190, 64, "module", name, [sub])
        s.arrow([(460, 137), (x + 95, 195)], GRAY, sw=1.3)
        s.arrow([(x + 95, 259), (460, 325)], GREEN, sw=1.3)
    s.box(310, 325, 300, 58, "data", "Shop.Contracts", ["integration events, IProductCatalog"])
    s.box(310, 420, 300, 58, "ext", "Shop.BuildingBlocks", ["IModule, IEventBus, roles, error handling"])
    s.arrow([(460, 383), (460, 420)], GRAY)
    s.add(f'<line x1="440" y1="215" x2="470" y2="240" stroke="{RED}" stroke-width="3"/>')
    s.add(f'<line x1="470" y1="215" x2="440" y2="240" stroke="{RED}" stroke-width="3"/>')
    s.save("solution-structure.svg")


def module_communication():
    s = Svg(1000, 400, "Module communication today and after extraction")
    s.title_text("How modules talk: today and after extracting a service", "Same IEventBus interface and the same handlers; only the transport changes")
    s.zone(15, 70, 470, 310, "Today: one process")
    s.zone(515, 70, 470, 310, "Later: separate services")

    s.box(35, 185, 120, 60, "module", "Ordering")
    s.box(195, 185, 130, 60, "infra", "IEventBus", ["in-process"])
    s.box(365, 120, 105, 50, "module", "Warehouse")
    s.box(365, 260, 105, 50, "module", "Reporting")
    s.arrow([(155, 215), (195, 215)], PURPLE)
    s.arrow([(325, 205), (365, 145)], PURPLE)
    s.arrow([(325, 225), (365, 285)], PURPLE)
    s.text(250, 355, "synchronous call, consistent and easy to test", 12, color="#4b5563")

    s.box(535, 120, 120, 60, "module", "Ordering", ["service"])
    s.cylinder(535, 240, 120, 75, "Ordering DB", ["+ outbox table"])
    s.box(700, 185, 130, 60, "infra", "Message broker", ["RabbitMQ / ASB"])
    s.box(865, 120, 105, 50, "module", "Warehouse", ["service"], size=13)
    s.box(865, 260, 105, 50, "module", "Reporting", ["service"], size=13)
    s.arrow([(595, 180), (595, 240)], GREEN, label="1. one transaction", at=(595, 213))
    s.arrow([(655, 290), (765, 290), (765, 245)], PURPLE, label="2. outbox relay", at=(715, 300))
    s.arrow([(830, 205), (865, 145)], PURPLE)
    s.arrow([(830, 225), (865, 285)], PURPLE)
    s.text(750, 355, "asynchronous, at-least-once: handlers are idempotent", 12, color="#4b5563")
    s.save("module-communication.svg")


def migration_roadmap():
    s = Svg(1110, 330, "Migration roadmap")
    s.title_text("Migration roadmap (Strangler Fig)", "Each step is shippable on its own; the old system keeps working until its part is replaced")
    steps = [
        ("infra", "Single sign-on", ["Deploy an identity", "provider, connect all", "four apps, retire", "the old logins"]),
        ("client", "Mobile API first", ["Mobile App Service", "calls the new", "backend instead of", "its own BLL/DAL"]),
        ("client", "Web apps", ["Online Shop and", "BackOffice use the", "API; their BLL/DAL", "are deleted"]),
        ("client", "Warehouse app", ["WinForms calls the", "HTTP API; the DB", "password leaves", "the workstations"]),
        ("data", "Split the data", ["Schema per module,", "events with outbox", "replace shared", "tables"]),
        ("data", "Isolate reporting", ["3rd party reads a", "reporting DB or API,", "no access to the", "production DB"]),
        ("module", "Scale out", ["Extract busy modules,", "add a broker, an API", "gateway and", "OpenTelemetry"]),
    ]
    s.add(f'<line x1="80" y1="95" x2="1030" y2="95" stroke="{LIGHT}" stroke-width="3"/>')
    for i, (kind, title, lines) in enumerate(steps):
        x = 15 + i * 155
        s.rect(x, 115, 145, 170, kind)
        s.add(f'<circle cx="{x + 72.5}" cy="95" r="15" fill="{KINDS[kind][1]}"/>')
        s.text(x + 72.5, 100, str(i + 1), 14, "700", color="#ffffff")
        s.text(x + 72.5, 142, title, 13.5, "700")
        for j, line in enumerate(lines):
            s.text(x + 72.5, 170 + j * 19, line, 11.5, color="#1f2937")
    legend = [("infra", "Security"), ("client", "Move clients to the API"), ("data", "Data"), ("module", "Scale")]
    for i, (kind, name) in enumerate(legend):
        x = 20 + i * 220
        s.rect(x, 300, 16, 16, kind, rx=3)
        s.text(x + 24, 313, name, 12, anchor="start", color="#374151")
    s.save("migration-roadmap.svg")


def outbox():
    s = Svg(1000, 340, "Transactional outbox in the Ordering module")
    s.title_text("Transactional outbox (Ordering module)", "The order and its event are committed together; publishing happens afterwards and is retried")
    s.box(25, 150, 160, 60, "module", "OrderingService", ["Add / Update order"])
    s.zone(215, 75, 270, 205, "One LiteDB transaction (ordering.db)")
    s.cylinder(230, 110, 115, 85, "orders", ["order state"])
    s.cylinder(360, 110, 115, 85, "outbox", ["OrderPlaced …", "status Pending"])
    s.text(350, 255, "commit both or neither", 12, color="#4b5563", italic=True)
    s.arrow([(185, 180), (230, 160)], GREEN, label="1. save", at=(200, 205))
    s.box(530, 115, 160, 60, "infra", "OutboxDispatcher", ["right after commit"])
    s.box(530, 215, 160, 60, "infra", "OutboxRelayService", ["on start, every 1 s"])
    s.arrow([(475, 145), (530, 145)], PURPLE, label="2. read pending", at=(502, 132))
    s.arrow([(610, 215), (610, 175)], GRAY, label="retries", at=(645, 198))
    s.box(735, 115, 130, 60, "infra", "IEventBus", ["in-process / ASB"])
    s.arrow([(690, 145), (735, 145)], PURPLE, label="3. publish", at=(712, 132))
    s.box(895, 90, 90, 45, "module", "Warehouse", size=13)
    s.box(895, 160, 90, 45, "module", "Reporting", size=13)
    s.arrow([(865, 135), (895, 115)], PURPLE)
    s.arrow([(865, 155), (895, 180)], PURPLE)
    s.text(20, 310, "4. Published: message marked Processed. Failed: stays Pending, next attempt after 1 s, 2 s, 4 s … (max 5 min); Poisoned after 10 attempts.", 12, anchor="start", color="#374151")
    s.text(20, 328, "Later messages wait behind a failed one, so events of an order never overtake each other. A crash after commit is recovered by the relay on start.", 12, anchor="start", color="#374151")
    s.save("outbox.svg")


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    current_architecture()
    target_architecture()
    order_flow()
    order_states()
    solution_structure()
    module_communication()
    migration_roadmap()
    outbox()
    print("Diagrams written to", os.path.normpath(OUT))
