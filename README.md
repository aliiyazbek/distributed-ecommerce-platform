# منصة تجارة إلكترونية موزّعة ولحظية

**Distributed Real-Time E-Commerce Platform**

مشروع مادة تطبيقات الإنترنت · جامعة دمشق · كلية الهندسة المعلوماتية · 2026

## فكرة المشروع

منصة تجارة إلكترونية صغيرة تعمل كما تعمل الأنظمة الحقيقية. التركيز على الأمان والأداء والتوسع والمراقبة، وليس على كثرة الوظائف أو تصميم الواجهة.

الوظائف الأساسية: تسجيل المستخدمين، إضافة المنتجات مع صورها وعرضها، إنشاء الطلبات، إدارة المخزون، متابعة حالة الطلب.

## المتطلبات

| # | المتطلب | الحالة | ما أُنجز |
|---|---|---|---|
| 1 | [تصميم الواجهات البرمجية والأمان (API Design & Security)](#المتطلب-الأول-تصميم-الواجهات-البرمجية-والأمان-api-design--security) | منجز | واجهات REST بإصدارات، وتوكن JWT مع الأدوار، والتحقق من المدخلات، ومعالجة موحّدة للأخطاء، وتحديد معدل محاولات الدخول |
| 2 | [التواصل بين الخدمات (gRPC)](#المتطلب-الثاني-التواصل-بين-الخدمات-grpc) | منجز | خدمة مخزون مستقلة بـ Node.js، وحجز بنود الطلب كلها أو لا شيء باستدعاء واحد، مع مهلات وتعويض عند الفشل |
| 3 | [الأداء والتخزين المؤقت](#المتطلب-الثالث-الأداء-والتخزين-المؤقت-performance--caching) | منجز | Redis وETag، وفهارس، واستدعاءات مجمّعة بدل N+1، ونسخة قراءة يرى فيها المستخدم ما كتبه فوراً |
| 4 | المعالجة غير المتزامنة واللحظية | منجز | [الطوابير وعامل البريد](#المتطلب-الرابع-الطوابير-غير-المتزامنة-وعامل-البريد)، و[التحديثات اللحظية مع الصلاحيات](#المتطلب-الرابع-التحديثات-اللحظية-والصلاحيات) |
| 5 | [التوسع وتوزيع الأحمال](#المتطلب-الخامس-التوسّع-وتوزيع-الأحمال-scalability--load-distribution) | منجز | 3 نسخ API خلف Nginx، و3 عمّال بريد، والاستمرارية عند توقف نسخة، وإصلاح المشاكل الخفية |
| 6 | [المراقبة وتتبع الأعطال](#المتطلب-السادس-المراقبة-وتتبع-الأعطال-monitoring--observability) | منجز | Prometheus وGrafana والتنبيهات بالبريد، وسجلات JSON مع معرّف التتبّع، وحماية البيانات |

## الفريق

| الاسم | الرقم الجامعي |
|---|---|
| علي أحمد يزبك | 1721123302 |
| نادر رشيد الرشيد | 1723236721 |
| مجد عبدالله سليط | 1721147216 |
| لانا أحمد السعدي | 1722194894 |
| ليسا هشام تليج | 1722195710 |

## طريقة العمل

- الفرع `main` محمي، ولا يُكتب عليه مباشرة.
- كل تعديل يكون في فرع مستقل (مثلاً `feature/auth`)، ثم يُفتح Pull Request يراجعه زميل قبل الدمج.
- لكل عضو Pull Request واحد على الأقل في كل متطلب.

## البنية العامة

```text
Browser ── React store (Vite :5173)
   │  /api  /images  /hubs (WebSocket)
   ▼
Nginx :5169 ── least_conn for /api · ip_hash for /hubs
   │
   ├──► api-1 ─┐
   ├──► api-2 ─┤   ASP.NET Core (.NET 10): Users · Products · Orders · Notifications
   └──► api-3 ─┤
               ├──► PostgreSQL :5432 (primary) ──streaming──► replica :5433 (reads)
               ├──► Redis :6379 (cache · auth rate limit · SignalR backplane)
               ├──► inventory-service :50051 (Node.js, gRPC) ──► schema inventory
               └──► RabbitMQ: exchange orders.events (through the outbox)
                       ├──► email.order-created ──► worker-1/2/3 ──► SMTP (Mailpit / Gmail)
                       └──► realtime.order-events ──► API ──► SignalR ──► Browser

Monitoring: Prometheus :9090 ──► Alertmanager :9093 ──► email (Mailpit)
            Alloy (container logs) ──► Loki ──► Grafana :3000
```

| الجزء | التقنية | المكان |
|---|---|---|
| الـ API | ASP.NET Core على ‎.NET 10. أربع وحدات (Users، Products، Orders، Notifications) لا تعتمد إحداها على الأخرى، وتتواصل عبر عقود MediatR المشتركة | `src/Host`، `src/Modules`، `src/Shared` |
| خدمة المخزون | Node.js مع gRPC، وعقد مشترك بين الطرفين | `inventory-service`، `Protos/inventory.proto` |
| عامل البريد | عملية ‎.NET مستقلة عن الـ API | `src/Workers/EmailWorker` |
| الواجهة | React 19 مع Vite | `frontend/ecommerce-store` |
| البيانات | PostgreSQL 16 (رئيسية ونسخة قراءة)، وRedis 7 | `docker/postgres` |
| الرسائل والتحديث اللحظي | RabbitMQ 4، وSignalR | `src/Shared/Messaging`، `src/Modules/Notifications/Realtime` |
| توزيع الأحمال والتشغيل | Nginx 1.27، وDocker Compose | `docker/nginx`، `docker-compose.yml` |
| المراقبة | OpenTelemetry، وPrometheus، وAlertmanager، وGrafana، وLoki، وAlloy | `docker/prometheus`، `docker/alertmanager`، `docker/grafana`، `docker/alloy` |
| الاختبارات | سكربتات Node وk6 | `tests/` |

## التشغيل

**المتطلبات على الجهاز:** Docker Desktop، و‎.NET 10 SDK مع أداة `dotnet-ef` لتطبيق التهجيرات (`dotnet tool install --global dotnet-ef`)، وNode.js 22 أو أحدث للواجهة وسكربتات الاختبار.

**1. قاعدة البيانات والتهجيرات (مرة واحدة على قاعدة بيانات جديدة).** لا تُطبَّق التهجيرات تلقائياً عند تشغيل الـ API:

```bash
docker compose up -d --wait postgres
dotnet ef database update --project src/Modules/Users --startup-project src/Host --context UsersDbContext
dotnet ef database update --project src/Modules/Products --startup-project src/Host --context ProductsDbContext
dotnet ef database update --project src/Modules/Orders --startup-project src/Host --context OrdersDbContext
dotnet ef database update --project src/Workers/EmailWorker --context EmailWorkerDbContext
```

> إذا كان على الجهاز PostgreSQL مثبّت محلياً على المنفذ `5432` فأوقفه قبل هذه الخطوة، وإلا وصلت التهجيرات إليه بدل حاوية Docker. البديل: تنفيذ التهجيرات بسكربت SQL داخل الحاوية كما في [المتطلب الخامس](#1-التشغيل-وتطبيق-التهجير-migrations).

**2. تشغيل النظام كاملاً (19 حاوية):**

```bash
docker compose up -d --build
docker compose ps
```

**3. حسابات التجربة:**

```bash
node tests/test-5/prepare.mjs
```

ينتظر السكربت جاهزية الـ API وخدمة المخزون، ثم ينشئ ثلاثة حسابات كلمة مرورها `RtTest123`: الزبونان `rt.customer@test.local` و`rt.customer2@test.local`، والمسؤول `rt.admin@test.local`، ويضبط مخزون المنتجات الموجودة على 100. على قاعدة بيانات جديدة يضيف المسؤول المنتجات من صفحة **Add product** في المتجر (الاسم والسعر والتصنيف والكمية والصورة).

كل حساب يُنشأ من المتجر يكون زبوناً (Customer). لجعل حساب ما مسؤولاً:

```bash
docker compose exec -T postgres psql -U ecommerce_user -d ecommerce_db -c "UPDATE users.\"Users\" SET \"RoleId\" = 1 WHERE \"Email\" = 'you@example.com';"
```

**4. الواجهة:**

```bash
cd frontend/ecommerce-store
npm install
npm run dev
```

| الخدمة | العنوان |
|---|---|
| المتجر | http://localhost:5173 |
| الـ API عبر Nginx (التوثيق التفاعلي Swagger على `/swagger`) | http://localhost:5169 |
| RabbitMQ (`ecommerce` / `ecommerce_password`) | http://localhost:15672 |
| Mailpit (بريد تأكيد الطلبات والتنبيهات) | http://localhost:8025 |
| Grafana (لوحة المراقبة) | http://127.0.0.1:3000 |
| Prometheus | http://127.0.0.1:9090 |
| Alertmanager | http://127.0.0.1:9093 |
| pgAdmin (`admin@admin.com` / `admin`) | http://localhost:5050 |

للتأكد من أن المراقبة تعمل: `node tests/test-6/stack-check.mjs`. لإيقاف النظام: `docker compose down` (تبقى البيانات في أحجام Docker).

## المتطلب الأول: تصميم الواجهات البرمجية والأمان (API Design & Security)

واجهات REST مقسّمة حسب الموارد، والإصدار جزء من المسار (`/api/v1/...`) عبر مكتبة Asp.Versioning، ويذكر الرد الإصدارات المدعومة في الترويسة `api-supported-versions`. التوثيق التفاعلي على http://localhost:5169/swagger: سجّل الدخول من `POST /api/v1/users/login`، ثم اضغط **Authorize** والصق التوكن، واكتب `1` في حقل `version` لتجربة المسارات المحمية.

### أهم المسارات

| الطريقة والمسار | من يستطيع | الوظيفة |
|---|---|---|
| `POST /api/v1/users/register` | الجميع، مع تحديد المعدل | إنشاء حساب زبون |
| `POST /api/v1/users/login` | الجميع، مع تحديد المعدل | تسجيل الدخول وإرجاع توكن JWT |
| `GET /api/v1/products?category=&page=&pageSize=` | أي مستخدم مسجّل | قائمة المنتجات مع الكمية المتوفرة من خدمة المخزون |
| `GET /api/v1/products/{id}` | أي مستخدم مسجّل | تفاصيل منتج |
| `POST /api/v1/products` | المسؤول | إضافة منتج مع صورته (`multipart/form-data`) |
| `PUT /api/v1/products/{id}` | المسؤول | تعديل منتج |
| `POST /api/v1/orders` | الزبون | إنشاء طلب |
| `GET /api/v1/orders?page=&pageSize=` | أي مستخدم مسجّل | طلبات الزبون نفسه، وكل الطلبات للمسؤول |
| `GET /api/v1/orders/{id}` | صاحب الطلب أو المسؤول | تفاصيل طلب، و`403` لغير صاحبه |
| `PATCH /api/v1/orders/{id}/status` | المسؤول | تغيير حالة الطلب |

### الأمان

| الجانب | التطبيق | المكان |
|---|---|---|
| كلمات المرور | تُخزَّن بعد تجزئتها (hash) بـ BCrypt، ولا تُخزَّن كنص صريح | `src/Modules/Users/Services/AuthService.cs` |
| الهوية | توكن JWT موقّع (HS256) صالح لساعتين، يحمل هوية المستخدم وبريده ودوره، ويُرفض فور انتهاء صلاحيته (`ClockSkew = 0`) | `AuthService.cs`، `src/Host/Program.cs` |
| الصلاحيات | دوران: `Admin` و`Customer` عبر `[Authorize(Roles = ...)]`، وكل حساب جديد زبون | `src/Modules/*/Controllers` |
| التحقق من المدخلات | FluentValidation: صيغة البريد، وكلمة مرور من 6 أحرف على الأقل فيها حرف كبير ورقم، وسعر أكبر من صفر، وصورة إلزامية للمنتج، وطلب غير فارغ بكميات موجبة دون تكرار منتج، وحدود الترقيم (`pageSize` من 1 إلى 100). الخطأ يعيد `400` مع السبب | `src/Modules/*/Validators`، والمتحكمات |
| معالجة الأخطاء | معالج موحّد: أي خطأ غير متوقع يعود `500` بصيغة `ProblemDetails` دون تفاصيل داخلية، ومعه `correlationId` للوصول إلى سطر الخطأ في السجلات | `src/Shared/GlobalExceptionHandler.cs` |
| تحديد المعدل | 5 طلبات كل 10 ثوانٍ لكل عنوان IP على تسجيل الدخول وإنشاء الحساب، ثم `429` مع `Retry-After`. العدّاد مشترك بين النسخ الثلاث في Redis، ومعه حدّ محلي في كل نسخة يحمي الدخول إذا تعطّل Redis | `src/Shared/Http/RedisAuthRateLimiterMiddleware.cs`، `Program.cs` |
| ترويسات الأمان | `X-Content-Type-Options: nosniff`، و`X-Frame-Options: DENY`، و`X-XSS-Protection` | `Program.cs` |

## المتطلب الثاني: التواصل بين الخدمات (gRPC)

المخزون خدمة مستقلة مكتوبة بـ Node.js (`inventory-service/server.js`)، تملك جدولي `inventory.stock` و`inventory.reservations` وتنشئهما عند التشغيل، ولا يصل إليهما الـ API إلا عبر gRPC على المنفذ `50051`. العقد المشترك هو `Protos/inventory.proto`: يولّد منه مشروع ‎.NET كود العميل عند البناء (`Grpc.Tools`)، وتقرؤه خدمة Node عند التشغيل.

| الدالة | من يستدعيها | ماذا تفعل |
|---|---|---|
| `InitializeStock` | Products عند إضافة منتج | إنشاء رصيد المنتج |
| `CheckQuantity` | Products في صفحة المنتج | كمية منتج واحد |
| `CheckQuantities` | Products في قائمة المنتجات | كميات الصفحة كلها باستدعاء واحد |
| `ReserveItems` | Orders عند إنشاء طلب | حجز كل بنود الطلب في معاملة واحدة: كلها أو لا شيء |
| `ReleaseOrder` | Orders عند الفشل بعد الحجز | إرجاع كل ما حُجز للطلب، وتكرار الاستدعاء آمن |

| الحالة | ما يحدث |
|---|---|
| طلبان في اللحظة نفسها على المنتج نفسه | تُقفل صفوف المخزون (`FOR UPDATE`) بترتيب ثابت حسب `product_id`، فلا يُباع أكثر من المتوفر ولا يحدث deadlock |
| مخزون غير كافٍ أو منتج غير موجود | ليس خطأ gRPC: يعود `Success = false` مع التفاصيل (`Shortages`، `MissingProductIds`)، ويرد الـ API بـ `400` ورسالة مثل `Insufficient stock for '<name>'. Requested: X, Available: Y.` |
| خدمة المخزون بطيئة أو متوقفة | لكل استدعاء مهلة: ثانيتان للكتابة وثانية للقراءة. في القراءة تظهر الكمية `0` بدل فشل الصفحة، وفي إنشاء الطلب يُرفض الطلب برسالة واضحة |
| انتهاء المهلة أثناء الحجز، أو فشل حفظ الطلب بعده | تعويض (Saga): يُستدعى `ReleaseOrder` فيعود المخزون، لأن الحجز قد يكون تمّ رغم انتهاء المهلة |
| تكرار الحجز للطلب نفسه | رقم الطلب مفتاح لمنع التكرار: الحجز الثاني يعيد `Already reserved` دون خصم جديد |
| فشل `InitializeStock` عند إضافة منتج | يُحذف المنتج حتى لا يبقى منتج بلا مخزون |

## المتطلب الثالث: الأداء والتخزين المؤقت (Performance & Caching)

| التحسين | التطبيق | المكان |
|---|---|---|
| التخزين المؤقت في Redis | Cache-aside على شكل Decorator حول مستودع المنتجات: المنتج (`product:{id}`) لمدة 300 ثانية، وصفحات القائمة لمدة 60 ثانية مع رقم إصدار في المفتاح. كل كتابة تحذف مفتاح المنتج وتغيّر رقم الإصدار، فلا تظهر بيانات قديمة. الكمية لا تُخزَّن أبداً لأنها تُقرأ حيّة من المخزون، وأسعار الطلبات تُقرأ من قاعدة البيانات مباشرة | `src/Modules/Products/Decorators/CachingProductRepositoryDecorator.cs` |
| تعطّل Redis | القراءة من قاعدة البيانات مباشرة، وتجاوز Redis لمدة 30 ثانية (Circuit Breaker) بدل انتظاره في كل طلب | `src/Shared/Caching/CacheCircuitBreaker.cs` |
| ETag | بصمة SHA-256 للرد، وإذا أرسل العميل `If-None-Match` بالبصمة نفسها يعود `304` دون جسم | `src/Shared/Http/ETagFilter.cs` |
| الفهارس | فهارس لترتيب قوائم المنتجات والطلبات وترقيمها، منها فهرس على `lower("Category")` لتصفية التصنيف، وفهرس فريد على البريد | تهجيرات `AddProductListIndexes` و`AddOrderListIndexes` و`AddUniqueUserEmailIndex` |
| إزالة N+1 بين الخدمات | استدعاء gRPC واحد لكميات الصفحة كلها (`CheckQuantities`)، وواحد لحجز الطلب كله (`ReserveItems`)، بدل استدعاء لكل منتج | `src/Modules/Products/Services/ProductService.cs`، `src/Modules/Orders/Services/OrderService.cs` |
| نسخة القراءة (Read Replica) | `postgres-replica` تتبع الرئيسية عبر streaming replication. تذهب القراءة إليها فقط إذا كانت قد طبّقت آخر كتابة يجب أن يراها القارئ (موقع WAL يُحفظ في Redis بعد كل كتابة)، وإلا فإلى الرئيسية، فيرى المستخدم ما كتبه فوراً (read-your-writes). تسجيل الدخول والكتابات وأسعار الطلبات دائماً على الرئيسية | `src/Shared/Data/ReadRouter.cs`، `src/Shared/Data/WritePositionInterceptor.cs` |

**كيف يظهر ذلك في الردود:** الترويسة `X-Cache: HIT | MISS | BYPASS` نتيجة الكاش، و`X-Db-Read: REPLICA | PRIMARY` مصدر القراءة، و`ETag` مع `304` عند تكرار الطلب نفسه.

للمقارنة قبل التحسين وبعده يمكن تعطيل الكاش بالمتغير `Caching__Enabled=false`، ونسخة القراءة بـ `ReadReplica__Enabled=false`. تفاصيل التصميم في [docs/performance-testing.md](docs/performance-testing.md) و[docs/database-index-changes.pdf](docs/database-index-changes.pdf) و[docs/caching-refactor-steps-4-6.pdf](docs/caching-refactor-steps-4-6.pdf).

## المتطلب الرابع: الطوابير غير المتزامنة وعامل البريد

عند إنشاء طلب يُنشر حدث في وسيط الرسائل RabbitMQ، ويردّ التطبيق على الزبون فوراً دون انتظار إرسال البريد. عاملٌ مستقل (Worker) يقرأ الحدث ويرسل بريد تأكيد حقيقياً، ولا تضيع أي رسالة حتى لو توقّف العامل.

> هذا القسم يغطي جزء الطوابير والبريد. صفحة متابعة الطلب اللحظية ولوحة المسؤول والتحقق من الصلاحيات قبل الاشتراك في القسم التالي.

### البنية

```
الزبون ──POST /api/v1/orders──► API
                                 │  معاملة واحدة في قاعدة البيانات:
                                 │  صف الطلب + صف في orders."OutboxMessages"
                                 ▼
                       OutboxPublisher (خدمة خلفية داخل الـ API)
                                 │  نشر + تأكيد من RabbitMQ (publisher confirm)، ثم حذف الصف
                                 ▼
                   exchange: orders.events (topic)
             ┌───────────────────┴────────────────────┐
     order.created                          order.created / order.status-changed
             ▼                                         ▼
  queue: email.order-created                 queue: realtime.order-events (القسم التالي)
             ▼
      EmailWorker ── فشل مؤقت ──► email.order-created.retry  (انتظار 10 ثوانٍ ثم العودة)
             │              بعد 3 محاولات أو فشل دائم ──► email.order-created.dlq
             ▼
       SMTP (Gmail أو Mailpit)
```

| المكوّن | المكان | الدور |
|---|---|---|
| عقد الرسائل | `src/Shared/Messaging` | أسماء الـ exchange ومفاتيح التوجيه، الحدثان `OrderCreatedEvent` و`OrderStatusChangedEvent`، وتعريف الطوابير المشترك `RabbitMqTopology` |
| صندوق الصادر (Transactional Outbox) | `src/Modules/Orders/Persistence/Outbox` | يُحفظ الحدث في نفس معاملة الطلب، فلا يضيع بين «حُفظ الطلب» و«أُرسلت الرسالة» |
| ناشر الصادر | `OutboxPublisher.cs` | يوقَظ فور الحفظ (مع فحص دوري كل ثانيتين احتياطاً)، ينشر مع تأكيد الوسيط، ثم يحذف الصف |
| عامل البريد | `src/Workers/EmailWorker` | عملية مستقلة عن الـ API: إقرار يدوي، إعادة المحاولة، طابور الرسائل الميتة، ومنع التكرار |

### لماذا لا تضيع أي رسالة

| الحالة | ما يحدث |
|---|---|
| RabbitMQ متوقف لحظة إنشاء الطلب | الطلب يُنشأ بنجاح والحدث ينتظر في جدول `OutboxMessages`، ثم يُنشر تلقائياً عند عودة RabbitMQ |
| العامل متوقف أو لم يُشغَّل بعد | الطابور `email.order-created` دائم (durable) والرسائل دائمة (persistent)، فتنتظر حتى يعود العامل. الطوابير تُعرَّف من الـ API أيضاً، فلا تُرمى رسائل لعدم وجود طابور |
| تعطّل العامل أثناء الإرسال | الإقرار يدوي (manual ack): لا تُحذف الرسالة من الطابور إلا بعد إرسال البريد، وإلا يعيد RabbitMQ تسليمها |
| فشل مؤقت (خادم البريد متوقف، مهلة، رمز 4xx) | تُرفض الرسالة فتنتقل إلى `email.order-created.retry`، تنتظر 10 ثوانٍ ثم تعود. عدد المحاولات من ترويسة `x-death` |
| فشل دائم (رمز 5xx، عنوان غير صالح) أو فشل المحاولة الثالثة | تُنسخ إلى `email.order-created.dlq` مع سبب الفشل في الترويسات (`x-failure-reason`, `x-failed-attempts`) بعد تأكيد الوسيط، ثم تُحذف من الطابور الرئيسي |
| وصول الرسالة نفسها مرتين | يُسجَّل `message_id` في جدول `email."ProcessedMessages"`، فلا يُرسل بريد ثانٍ |

الضمان هو التسليم مرة واحدة على الأقل (at-least-once): قد يتكرر بريدٌ واحد إذا تعطّل العامل في اللحظة بين الإرسال وتسجيل الرسالة، لأن إرسال البريد وقاعدة البيانات لا يجمعهما معاملة واحدة، لكن لا تضيع أي رسالة.

### التشغيل

ضمن خطوات [التشغيل](#التشغيل) أعلاه: الـ API ينشر الأحداث، والعمّال الثلاثة `worker-1` و`worker-2` و`worker-3` يستهلكونها من الطابور نفسه، وجدول `email."ProcessedMessages"` يُنشأ بتهجير `EmailWorkerDbContext`. لوحة RabbitMQ على http://localhost:15672 (المستخدم `ecommerce` / `ecommerce_password`).

افتراضياً يرسل العمّال إلى **Mailpit** (صندوق بريد محلي للتجربة: http://localhost:8025)، فلا تُرسل رسائل حقيقية أثناء التطوير.

### الإرسال الحقيقي عبر Gmail

العمّال داخل Docker يأخذون إعدادات البريد من `docker-compose.yml` (Mailpit). للإرسال الحقيقي أوقفهم (`docker compose stop worker-1 worker-2 worker-3`)، واضبط الإعدادات التالية، ثم شغّل العامل محلياً من `src/Workers/EmailWorker` بالأمر `dotnet run` (يقرأ user-secrets في بيئة Development):

1. فعّل التحقق بخطوتين في حساب Google، ثم أنشئ «كلمة مرور تطبيق» (App Password): https://myaccount.google.com/apppasswords
2. خزّن الإعدادات في **user-secrets** (خارج المستودع، لا تُرفع إلى GitHub أبداً):

```bash
cd src/Workers/EmailWorker
dotnet user-secrets set "Email:Host" "smtp.gmail.com"
dotnet user-secrets set "Email:Port" "587"
dotnet user-secrets set "Email:Security" "StartTls"
dotnet user-secrets set "Email:UserName" "your.address@gmail.com"
dotnet user-secrets set "Email:FromAddress" "your.address@gmail.com"
dotnet user-secrets set "Email:Password" "<app password>"
```

عند التشغيل يطبع العامل الخادم المستخدم (دون كلمة المرور)، مثلاً: `Sending emails via smtp.gmail.com:587 (StartTls)`. للعودة إلى Mailpit: `dotnet user-secrets clear`.

> البريد يُرسل إلى عنوان الزبون المسجّل في التوكن، لذلك سجّل للعرض حساب زبون ببريد حقيقي تستطيع فتحه.

### سيناريو العرض (المناقشة)

**1. إيقاف العامل لا يضيّع أي بريد**

1. أوقف العمّال: `docker compose stop worker-1 worker-2 worker-3`.
2. أنشئ طلبين أو ثلاثة من المتجر. الـ API يرد فوراً `201`.
3. في لوحة RabbitMQ ← **Queues**: الطابور `email.order-created` يحتوي الرسائل تنتظر.
4. شغّل العمّال: `docker compose start worker-1 worker-2 worker-3`، فتُرسل كل الرسائل ويصبح الطابور فارغاً.

**2. إعادة المحاولة ثم طابور الرسائل الميتة (DLQ)**

```bash
docker compose stop worker-1 worker-2 worker-3
cd src/Workers/EmailWorker
Email__SimulateFailure=true dotnet run       # كل إرسال يفشل فشلاً مؤقتاً
```

أنشئ طلباً وراقب السجل: `attempt 1/3` ← انتظار 10 ثوانٍ ← `attempt 2/3` ← `attempt 3/3` ← `Moving to the DLQ`. في لوحة RabbitMQ تظهر الرسالة في `email.order-created.dlq`، ومن **Get messages** تظهر الترويسات `x-failure-reason` و`x-failed-attempts`. بديل واقعي دون عامل محلي: أوقف Mailpit (`docker compose stop mailpit`) فيفشل إرسال العمّال في Docker فشلاً مؤقتاً. بعد العرض: `docker compose start mailpit worker-1 worker-2 worker-3`.

**3. توقّف RabbitMQ نفسه**

`docker compose stop rabbitmq`، ثم أنشئ طلباً: الطلب ينجح والحدث يبقى في جدول `orders."OutboxMessages"`. بعد `docker compose start rabbitmq` يُنشر تلقائياً ويصل البريد.

## المتطلب الرابع: التحديثات اللحظية والصلاحيات

تتحدّث صفحة متابعة الطلب ولوحة المسؤول لحظياً دون تحديث الصفحة: يظهر الطلب الجديد فوراً في لوحة المسؤول، وتظهر موافقة المسؤول (وأي تغيير في الحالة) فوراً في صفحة الزبون. ولا يُفتح أي اتصال قبل التحقق من هوية المستخدم وصلاحيته.

### البنية

```
exchange: orders.events ──order.created / order.status-changed──► queue: realtime.order-events
                                                                          │
                                                        OrderEventsConsumer (خدمة خلفية داخل الـ API)
                                            ┌─────────────────────────────┴─────────────────────────────┐
                                     order.created                                         order.status-changed
                                            ▼                                                           ▼
                       /hubs/admin-orders  (المسؤول فقط)                             /hubs/orders  (الزبون فقط)
                       إلى كل المسؤولين: OrderCreated                          إلى صاحب الطلب فقط: OrderStatusChanged
                                            ▼                                                           ▼
                       صفحة All orders: يظهر الطلب في الأعلى                   صفحة الطلب: الحالة وشريط التقدّم
```

| المكوّن | المكان | الدور |
|---|---|---|
| قناتا SignalR | `src/Modules/Notifications/Realtime/OrdersHub.cs` و`AdminOrdersHub.cs` | اتصال WebSocket عبر SignalR. لا تحتوي القناتان أي دالة: المتصفح لا يطلب شيئاً، والخادم وحده يرسل |
| المستهلك | `src/Modules/Notifications/Realtime/OrderEventsConsumer.cs` | يقرأ طابوره الخاص، ويرسل كل حدث إلى القناة المناسبة، ثم يُقرّ بالرسالة |
| التوكن في الرابط | `src/Host/Program.cs` | المتصفح لا يرسل ترويسات مع WebSocket، فيُقبل `access_token` من الرابط لمسارات `/hubs` فقط |
| الواجهة | `frontend/ecommerce-store/src/services/realtime.js` | الاتصال وإعادة الاتصال التلقائية، وتستخدمه صفحة الطلب وصفحة All orders |
| حالة «موافق عليه» | `OrderStatus.Approved` | حالة جديدة بين `Pending` و`Shipped`، تُخزَّن نصاً فلا تحتاج migration |

### الصلاحيات قبل الاشتراك

يجري الفحص على الخادم عند فتح الاتصال، قبل أي اشتراك:

| الحالة | النتيجة |
|---|---|
| بدون توكن، أو بتوكن معدَّل، أو منتهي الصلاحية | `401` ولا يُفتح الاتصال |
| زبون يفتح قناة المسؤول، أو مسؤول يفتح قناة الزبون | `403` |
| انتهاء صلاحية التوكن أثناء الاتصال | يغلق الخادم الاتصال تلقائياً (`CloseOnAuthenticationExpiration`) |
| زبون آخر | لا يصله أي حدث: يُرسل الحدث إلى صاحب الطلب فقط (`Clients.User`) حسب هويته في التوكن الموقّع، ولا توجد دالة يطلب بها المتصفح طلب غيره |

### الموثوقية

| الحالة | ما يحدث |
|---|---|
| طابور مستقل | `realtime.order-events` منفصل عن طوابير البريد، فلكلٍّ نسخته، وإيقاف عامل البريد لا يؤثر على التحديثات اللحظية |
| تعطّل الـ API أثناء المعالجة | الإقرار بعد الإرسال، فيعيد RabbitMQ تسليم الرسالة |
| رسالة تالفة | تُرفض دون إعادة، فلا توقف الطابور |
| تكرار الرسالة أو وصولها بغير ترتيبها | تطبّق الواجهة الحالة فقط إذا كان `changedAt` أحدث، وتتجاهل الطلب الجديد إذا كان موجوداً |
| انقطاع الاتصال | تعيد الواجهة الاتصال تلقائياً، ثم تعيد تحميل البيانات مرة واحدة لتلتقط ما فاتها |
| RabbitMQ متوقف عند تشغيل الـ API | يعيد المستهلك المحاولة كل 5 ثوانٍ |

### التشغيل

ضمن خطوات [التشغيل](#التشغيل) أعلاه: الواجهة (`npm run dev`) تمرّر `/hubs` إلى Nginx مع دعم WebSocket، وNginx يُبقي كل متصفح على نسخة واحدة (`ip_hash`)، وRedis Backplane يوصل الأحداث بين النسخ الثلاث (المتطلب الخامس).

### سيناريو العرض (المناقشة)

افتح المتجر في متصفحين منفصلين (مثلاً نافذة عادية ونافذة خاصة): الأول بحساب زبون، والثاني بحساب مسؤول.

**1. الطلب الجديد يظهر فوراً في لوحة المسؤول:** المسؤول على صفحة **All orders**، والزبون ينشئ طلباً، فيظهر الطلب في أعلى القائمة فوراً دون تحديث الصفحة.

**2. موافقة المسؤول تظهر فوراً في صفحة الزبون:** الزبون على صفحة طلبه، والمسؤول يفتح الطلب نفسه ويختار `Approved` ثم **Save**، فتتغير الحالة وشريط التقدّم عند الزبون فوراً دون تحديث الصفحة.

**3. الصلاحيات:** التوكن من أدوات المطوّر ← Application ← Local Storage ← `store.token`.

```bash
curl -i -X POST "http://localhost:5169/hubs/admin-orders/negotiate?negotiateVersion=1"                              # 401: بدون توكن
curl -i -X POST "http://localhost:5169/hubs/admin-orders/negotiate?negotiateVersion=1&access_token=<توكن زبون>"     # 403: ليس مسؤولاً
curl -i -X POST "http://localhost:5169/hubs/orders/negotiate?negotiateVersion=1&access_token=<توكن مسؤول>"          # 403: قناة الزبائن فقط
```

**4. داخل RabbitMQ:** في لوحة RabbitMQ يظهر الطابور `realtime.order-events`، واتصال باسم `api-realtime` من كل نسخة API.

## المتطلب الخامس: التوسّع وتوزيع الأحمال (Scalability & Load Distribution)

يعمل النظام في هذا المتطلب عبر 3 نسخ متطابقة من الـ API (`api-1`، `api-2`، `api-3`) خلف موزّع الحمل Nginx، و3 عمّال بريد (`worker-1`، `worker-2`، `worker-3`) يتقاسمون المهام من نفس طابور RabbitMQ.

### 1. التشغيل وتطبيق التهجير (Migrations)

1. على قاعدة بيانات جديدة، يجب تطبيق تهجيرات EF Core الأربعة (بما فيها جدول `email."ProcessedMessages"` الخاص بعامل البريد):

```bash
dotnet ef database update --project src/Modules/Users --startup-project src/Host --context UsersDbContext
dotnet ef database update --project src/Modules/Products --startup-project src/Host --context ProductsDbContext
dotnet ef database update --project src/Modules/Orders --startup-project src/Host --context OrdersDbContext
dotnet ef database update --project src/Workers/EmailWorker --context EmailWorkerDbContext
```

في حال وجود PostgreSQL محلي على المنفذ `5432`، يمكن توليد سكربت SQL وتنفيذه مباشرة داخل حاوية Docker:

```bash
dotnet ef migrations script --idempotent --project src/Workers/EmailWorker --context EmailWorkerDbContext -o email.sql
docker exec -i distributed-ecommerce-platform-postgres-1 psql -U ecommerce_user -d ecommerce_db < email.sql
```

2. تشغيل جميع الحاويات عبر Docker Compose (14 حاوية لهذا المتطلب، و19 مع أدوات المراقبة من المتطلب السادس):

```bash
docker compose up -d --build
docker compose ps
```

> عند التشغيل عبر Docker Compose لا تشغّل `dotnet run` ولا `node inventory-service/server.js` محلياً، لأن المنفذين `5169` و`50051` مستخدمان من Nginx وحاوية المخزون.

### 2. أوامر التحكم بالنسخ والعمّال

```bash
docker compose stop api-2            # إيقاف نسخة API بشكل طبيعي
docker compose start api-2           # إعادة تشغيل نسخة API
docker compose kill api-3            # إيقاف مفاجئ لمحاكاة انهيار نسخة
docker compose stop worker-3         # إيقاف عامل بريد
docker compose start worker-3        # إعادة تشغيل عامل بريد
docker compose logs --tail 20 api-1  # عرض سجلات نسخة محددة
docker compose logs worker-1 worker-2 worker-3  # عرض سجلات العمّال الثلاثة
```

### 3. تبرير استراتيجية توزيع الأحمال

- **طلبات الـ API (`/`): `least_conn`** — الطلبات بلا حالة (Stateless) بفضل توكن JWT الموقّع بنفس المفتاح في جميع النسخ والبيانات المشتركة في PostgreSQL وRedis. كلفة الطلبات غير متساوية (قراءة منتج من الكاش تستغرق أجزاء من الميلي ثانية، بينما إنشاء طلب يتضمن اتصال gRPC بالمخزون ومعاملة قاعدة بيانات وOutbox)، لذلك يوجّه `least_conn` كل طلب جديد للنسخة الأقل انشغالاً بدلاً من التوزيع الأعمى (Round Robin).
- **قنوات التحديث اللحظي (`/hubs/`): `ip_hash`** — يبدأ اتصال SignalR بطلب `negotiate` ثم يرتقي إلى WebSocket ويجب أن يصلا لنفس النسخة، لذلك يضمن `ip_hash` الالتصاق (Sticky Sessions) بينما يتولى Redis Backplane إيصال الأحداث بين جميع النسخ.
- **الاستمرارية (Failover):** يراقب Nginx النسخ بشكل سلبي (`max_fails=2 fail_timeout=10s`) مع مهلة اتصال قصيرة (`proxy_connect_timeout 2s`) وإعادة توجيه تلقائية عبر `proxy_next_upstream` للطلبات الآمنة (دون `non_idempotent` لتجنب تكرار طلبات POST).

### 4. المشاكل الخفية عند الانتقال من نسخة واحدة إلى ثلاث (قبل وبعد الإصلاح)

| المشكلة (الحالة المحلية) | ماذا تعطل مع 3 نسخ | الإصلاح المطبّق | النتيجة قبل الإصلاح | النتيجة بعد الإصلاح |
|---|---|---|---|---|
| عدّاد محاولات الدخول في الذاكرة المحلية | سمحت كل نسخة بـ 5 محاولات (15 بدل 5) | `RedisAuthRateLimiterMiddleware` عبر سكربت Lua ذري في Redis | 15 محاولة عبر 3 نسخ | 5 محاولات `401` ثم `429` من أي نسخة |
| إخفاء عنوان العميل وتزوير `X-Forwarded-For` | أظهر Nginx عنوانه، وتجاوز مهاجم الحد بترويسة مزيّفة | `UseForwardedHeaders` مع `ForwardLimit = 1` وكتابة `$remote_addr` في Nginx | 8 من 8 محاولات مسموحة مع ترويسة مزيّفة | 5 محاولات `401` ثم 3 ردود `429` |
| اتصالات SignalR محفوظة في ذاكرة النسخة | استهلكت نسخة واحدة الحدث وفقدت النسختان الأخريان التحديث | إضافة Redis Backplane (`AddStackExchangeRedis`) و`ip_hash` على `/hubs/` | التحديث يصل لنسخة واحدة فقط | وصول `6/6` تحديثات عبر جميع النسخ |
| تخزين صور المنتجات داخل القرص المحلي للحاوية | ملف مرفوع على `api-1` يعيد `404` من `api-2` و`api-3` | ربط حجم Docker مشترك `uploads-data` على `/app/wwwroot/images` | `404` من النسخ الأخرى | `200` من جميع النسخ (`3/3/3`) |
| سباق العمّال الثلاثة على نفس الرسالة (`OrderCreatedConsumer`) | فحص عاملان `ProcessedMessages` معاً قبل الإدراج فأُرسل البريد مرتين | حجز ذري داخل معاملة عبر `INSERT ... ON CONFLICT ("MessageId") DO NOTHING` | 6 من 10 رسائل أُرسلت مرتين | 0 من 10 مكررة (بريد واحد لكل رسالة) |
| انتظار Nginx 60 ثانية عند فحص نسخة متوقفة | علق طلب واحد حتى قُطع الاختبار واستغرق 56 ثانية | إضافة `proxy_connect_timeout 2s;` في `nginx.conf` | 56 ثانية مع 1 طلب مقطوع | 26.5 ثانية، `0` مقطوعة، `0.00%` أخطاء (`max=2.01s`) |
| حفظ Nginx لعناوين IP النسخ عند البدء فقط | إعادة إنشاء `api-2` بعنوان IP جديد أخرجته من التوزيع | إضافة `resolver 127.0.0.11` و`zone` و`resolve` في `nginx.conf` | `api-2` استقبل `0` طلبات | عاد تلقائياً بالتوزيع `10 / 10 / 10` |
| عنوان خدمة المخزون `127.0.0.1` ثابتاً في الكود | داخل الحاوية يشير للحاوية نفسها لا لخدمة المخزون | تمرير `GrpcServices__InventoryUrl=http://inventory-service:50051` | فشل اتصال gRPC | نجاح إنشاء الطلبات (`201`) |
| تعدد ناشري الـ Outbox عبر 3 نسخ API | احتمال نشر نفس الصف مرتين لولا القفل | القفل الموجود مسبقاً `FOR UPDATE SKIP LOCKED` في `OutboxPublisher` | — | عدم تكرار النشر، وOutbox فارغ بعد الإرسال |

### 5. اختبار الحمل (500 طلب) وإيقاف نسخة أثناء التشغيل

سكربت اختبار الحمل موجود في `tests/load/load.js` ويُنفَّذ عبر `grafana/k6` بمعدل 20 طلباً في الثانية لمدة 25 ثانية (500 طلب):

```bash
docker run --rm --network distributed-ecommerce-platform_default -v "$(pwd)/tests/load:/scripts" grafana/k6 run /scripts/load.js
```

أثناء تشغيل الاختبار (بعد ~8 ثوانٍ) أوقف إحدى النسخ:

```bash
docker compose stop api-2
```

**النتائج المُثبتة:**
- **مع `docker stop api-2`:** 501 طلب مكتمل، `0.00%` أخطاء، `0` طلبات مقطوعة، التوزيع `api-1: 225` / `api-2: 50` / `api-3: 226` خلال 26.5 ثانية.
- **مع `docker kill api-3`:** 501 طلب مكتمل، `0.00%` أخطاء، `0` طلبات مقطوعة، التوزيع `api-1: 226` / `api-2: 225` / `api-3: 50` خلال 26.6 ثانية.
- **العمّال الثلاثة:** 15 طلباً متتابعاً وُزِّعت `5 / 5 / 5`، و30 طلباً متزامناً أنتجت 30 بريداً (`11 / 10 / 9`) مع `0` مفقود و`0` مكرر.

## المتطلب السادس: المراقبة وتتبع الأعطال (Monitoring & Observability)

الهدف معرفة ما يحدث داخل النظام، والعلم بالمشكلة قبل أن يخبرنا بها المستخدم. كل أدوات المراقبة تعمل ضمن نفس `docker compose`.

### 1. البنية

```
api-1/2/3 :8080/metrics ─┐
worker-1/2/3 :9464 ──────┼──► Prometheus ──(alerts.yml)──► Alertmanager ──► بريد ops@ecommerce.local (Mailpit)
inventory-service :9464 ─┤        │
rabbitmq :15692 ─────────┘        ▼
                               Grafana ◄── Loki ◄── Alloy ◄── سجلات JSON لكل الحاويات (stdout)
```

| المكوّن | الملفات | الدور |
|---|---|---|
| مقاييس الـ API | `src/Host/Program.cs` (OpenTelemetry + `/metrics`) | عدد الطلبات وزمن الاستجابة والحالة لكل نسخة، وCPU والذاكرة |
| مقاييس عامل البريد | `src/Workers/EmailWorker/Messaging/EmailMetrics.cs`، `Program.cs` | `email_worker_messages_total{result=sent\|retry\|duplicate\|dead_letter}` على المنفذ 9464 |
| مقاييس خدمة المخزون | `inventory-service/observability.js` (`prom-client`) | `grpc_server_handling_seconds` لكل دالة gRPC ونتيجتها |
| حجم الطوابير | الـ plugin المدمج `rabbitmq_prometheus` | `rabbitmq_detailed_queue_messages_ready` لكل طابور |
| Prometheus | `docker/prometheus/prometheus.yml` | يقرأ كل الخدمات كل 5 ثوانٍ |
| التنبيهات | `docker/prometheus/alerts.yml`، `docker/alertmanager/alertmanager.yml` | القواعد وإرسال البريد |
| اللوحة | `docker/grafana/` | مصادر البيانات ولوحة "E-Commerce Platform: live monitoring" جاهزة عند التشغيل |
| السجلات | `docker/alloy/config.alloy` + Loki | جمع سجلات الحاويات وعرضها في Grafana |
| سجلات JSON ومعرّف التتبّع | `src/Shared/Observability/*`، `src/Shared/Http/CorrelationIdMiddleware.cs`، `docker/nginx/nginx.conf` | سجل JSON واحد لكل سطر، و`X-Correlation-ID` عبر كل الخدمات |

### 2. التشغيل

1. على قاعدة بيانات موجودة من قبل يكفي تطبيق التهجير الجديد (عمود `CorrelationId` في جدول `orders."OutboxMessages"`). على قاعدة جديدة اتبع خطوات [التشغيل](#التشغيل) أعلاه:

```bash
dotnet ef database update --project src/Modules/Orders --startup-project src/Host --context OrdersDbContext
```

2. تشغيل كل الحاويات (19 حاوية) وتجهيز بيانات الاختبار:

```bash
docker compose up -d --build
node tests/test-5/prepare.mjs
node tests/test-6/stack-check.mjs
```

| الأداة | العنوان |
|---|---|
| Grafana (اللوحة، دخول مباشر للعرض، `admin`/`admin` للتعديل) | http://127.0.0.1:3000 |
| Prometheus | http://127.0.0.1:9090 |
| Alertmanager | http://127.0.0.1:9093 |
| Mailpit (بريد التنبيهات) | http://localhost:8025 |

### 3. المقاييس على اللوحة

- **عدد الطلبات لكل نسخة:** `sum by (instance) (rate(http_server_request_duration_seconds_count{job="api"}[...]))`، ومجموع كل نسخة خلال الفترة.
- **زمن الاستجابة:** p50 وp95 وp99 من `http_server_request_duration_seconds_bucket`، لكل نسخة ولكل النظام.
- **الأخطاء:** نسبة ردود 5xx، والردود حسب الفئة (2xx/4xx/5xx)، وأخطاء gRPC في خدمة المخزون، ونتائج عامل البريد.
- **حجم الطابور:** الرسائل المنتظرة وقيد المعالجة وعدد المستهلكين لكل طابور، مع خط عتبة التنبيه (20).
- إضافة لذلك: حالة كل خدمة (UP/DOWN)، والتنبيهات الحالية، وCPU والذاكرة، وسجلات Loki (رحلة طلب حسب معرّف التتبّع، والتحذيرات والأخطاء).

### 4. التنبيهات

| التنبيه | الشرط | المستوى |
|---|---|---|
| `QueueBacklog` (امتلاء الطابور) | أكثر من 20 رسالة منتظرة في طابور (عدا `retry` و`dlq`) لمدة 30 ثانية | warning |
| `HighErrorRate` (ارتفاع الأخطاء) | أكثر من 5% من طلبات الـ API انتهت بـ 5xx خلال دقيقة، مع أكثر من 0.2 طلب/ثانية، لمدة 30 ثانية | critical |
| `InventoryErrors` | أكثر من 5% من استدعاءات gRPC للمخزون فشلت، لمدة 30 ثانية | critical |
| `ServiceDown` (إيقاف خدمة) | Prometheus لا يصل لنسخة API أو عامل أو خدمة المخزون أو RabbitMQ لمدة 30 ثانية | critical |

يرسل Alertmanager بريداً إلى `ops@ecommerce.local` عند انطلاق التنبيه (`FIRING`) وعند زواله (`RESOLVED`).

### 5. السجلات ومعرّف التتبّع (Correlation ID)

- كل الخدمات تكتب سطر JSON واحداً لكل حدث بنفس الحقول: `timestamp`، `level`، `service`، `instance`، `correlationId`، `message`، والقيم الإضافية.
- **مسار المعرّف:** Nginx يقبل `X-Correlation-ID` السليم (حروف وأرقام و`._-` حتى 64 حرفاً) أو يولّد واحداً، ويعيده في الرد ← الـ API (`CorrelationIdMiddleware` و`AsyncLocal`) ← خدمة المخزون عبر metadata الـ gRPC ← عمود `CorrelationId` في الـ Outbox ← خاصية `correlation_id` في رسالة RabbitMQ ← عامل البريد ومستهلك SignalR.
- يحتوي رد الخطأ 500 على `correlationId` للوصول لسطر الخطأ مباشرة.
- في Grafana: الصق المعرّف في مربع **Correlation ID** أعلى اللوحة لرؤية رحلة الطلب كاملة.

### 6. حماية البيانات

- لا تُسجَّل أجسام الطلبات ولا الـ query string: Nginx يسجّل `$uri`، والـ API يسجّل `Path` فقط (فالتوكن في `?access_token=` لا يُكتب).
- أي حقل اسمه حساس (`password`، `token`، `secret`، `authorization`، `connectionString`...) يُكتب `***` (`SensitiveData.cs` في ‎.NET و`redact` في pino).
- أنماط تخفي JWT و`Bearer ...` و`password=...` داخل أي نص، حتى في رسائل الاستثناءات.
- مزوّد السجل الوحيد هو الـ formatter الذي يطبّق الإخفاء (`ClearProviders`).

### 7. الإثباتات والنتائج

**اللوحة أثناء الضغط، وتنبيه عند إيقاف خدمة:** `node tests/test-6/load-run.mjs 40 180 60 api-2` (k6 بمعدل 40 طلباً في الثانية لمدة 3 دقائق، وإيقاف `api-2` بعد 60 ثانية):

- 7203 طلباً، `0.00%` أخطاء، `p95 = 9.7 ms`.
- بعد إيقاف `api-2` انتقل الحمل إلى `api-1` و`api-3` (من 13 إلى 20 طلباً في الثانية لكل منهما) دون أخطاء للمستخدم، بينما انطلق `ServiceDown api-2` ووصل البريد خلال حوالي 50 ثانية.

![اللوحة أثناء الضغط مع تنبيه ServiceDown](docs/monitoring/dashboard-under-load.png)

![بريد التنبيه في Mailpit](docs/monitoring/alert-email.png)

**التنبيهات:** `node tests/test-6/alerts.mjs down inventory-service` و`backlog 30` و`errors`:

| السيناريو (الأزمنة من لحظة الإيقاف) | pending | firing | وصول البريد | RESOLVED بعد الإصلاح |
|---|---|---|---|---|
| إيقاف `inventory-service` | 10 ث | 39 ث | 49 ث | نعم |
| إيقاف العمّال الثلاثة + 30 طلباً (`QueueBacklog`، 30 رسالة) | 13 ث | 44 ث | 54 ث | نعم (فرغ الطابور خلال 3 ث بعد عودة العمّال) |
| إيقاف PostgreSQL أثناء حمل 10 طلبات/ث (`HighErrorRate` بنسبة 16.4%، ومعه `InventoryErrors`) | 36 ث | 66 ث | 76 ث | نعم |

**تتبّع رحلة طلب واحد:** `node tests/test-6/trace.mjs` ينشئ طلباً بمعرّف معروف ويجمع سجلاته من 8 حاويات (11 من 11 فحصاً):

```
+    0 ms  api-3              info  Creating order for user fe50bb44-... with 1 items
+  178 ms  inventory-service  info  ReserveItems handled
+  337 ms  api-3              info  Created order 11d4c6c0-... in 336ms
+  352 ms  api-3              info  Published order.created message 01a23734-... to RabbitMQ
+  361 ms  nginx              info  POST /api/v1/orders 201
+  361 ms  api-3              info  HTTP POST /api/v1/orders responded 201 in 463.7 ms
+  368 ms  api-3              info  Pushed order.created message 01a23734-... to the SignalR clients
+  391 ms  worker-3           info  Received message 01a23734-... for order 11d4c6c0-... (attempt 1/3)
+ 1024 ms  worker-3           info  Confirmation email for order 11d4c6c0-... sent to rt.customer@test.local via mailpit
```

![رحلة طلب واحد في Grafana](docs/monitoring/request-journey.png)

**حماية البيانات:** `node tests/test-6/secrets-check.mjs` (تسجيل دخول صحيح وخاطئ، توكن في الترويسة وفي رابط SignalR، توكن مزوّر، وسرّ مكتوب في حقل بحث): `0` ظهور لكلمة المرور أو التوكن أو كلمات مرور قاعدة البيانات في كل السجلات، والسرّ المكتوب ظهر `password=***` (12 من 12 فحصاً).

### 8. مشكلة كشفتها المراقبة

عند إيقاف PostgreSQL، انهارت خدمة المخزون (`Unhandled 'error' event` من `pg.Pool`) ولم تعد للعمل، وكشفها تنبيه `ServiceDown inventory-service` مباشرة. أُضيف `pool.on('error', ...)` في `inventory-service/server.js`، فأصبحت الخدمة تسجّل الخطأ وتعيد الاتصال تلقائياً عند عودة قاعدة البيانات.


### Requirement 1: API contract, authorization and configuration

Canonical authentication routes are `POST /api/v1/users/login` and `POST /api/v1/users/register`. The `/api/users/*` aliases remain available and share the same distributed rate-limit counter. Registration returns the existing auth payload with status `201`, without a misleading Login location. Product creation uses `POST /api/v1/products`; `POST /api/v1/products/CreateProduct` remains an alias. Existing list/search, update, order and hub routes are preserved. OpenAPI substitutes `/api/v1/...` in Development.

Services return `Result<T>` internally; successful HTTP payloads stay unwrapped. Errors use RFC 9457 `application/problem+json`: `type`, `title`, `status`, `detail`, `instance`, and `correlationId` (matching `X-Correlation-ID`). Validation adds an `errors` field map. Clients read `detail`, then `title`, then legacy `message`. Domain errors map to 400 (validation), 401, 403, 404, 409 (including insufficient stock), or 503 (inventory unavailable). Redis and local fallback limits return 429 with `Retry-After`; unexpected exceptions return a safe 500. An inventory outage is reported as 503 instead of presenting live stock as zero; the frontend already treats 503 as unavailable. The stock-shortage detail retains the format parsed by the cart.

Authentication is required by default. Login/register are explicitly anonymous. Swagger in Development and existing static images remain accessible; `/metrics` is explicitly anonymous internally and is blocked externally by Nginx. Customers can create orders; Admins can create/update products, change order status and send notifications. Order detail access uses an authorization handler that permits only the owner or an Admin. SignalR JWT query tokens are accepted only under `/hubs`; expiry closes connections as before. Cache, replica, ETag, instance and correlation headers remain in place.

JWT options bind from `Jwt`: configure `Jwt__Key` (at least 32 characters), `Jwt__Issuer` (default `ecommerce-api`), `Jwt__Audience` (default `ecommerce-clients`), and `Jwt__ExpirationMinutes` (default 120, allowed 1?1440). Options validate at startup. Only Development permits the clearly marked fallback signing key. Signing and Bearer validation share these options and enforce issuer, audience and expiry with zero clock skew. Tokens issued before issuer/audience validation was enabled require signing in again.

Notification SMTP options bind from `Email`, then the legacy `Smtp` section, then `Notifications:Smtp` (highest priority). Use `Notifications__Smtp__Host`, `Port`, `FromAddress`, `EnableSsl`, `UserName`, and `Password`; legacy `Smtp__From` remains supported. Configure credentials through environment variables or user secrets, and omit them for an unauthenticated relay. `Email__Security=None` maps to no STARTTLS; other Email security values enable STARTTLS for this module. SMTP host, port, sender, optional credentials and announcement recipient validate at startup. Local appsettings use the existing Mailpit relay at localhost:1025; Compose APIs use mailpit:1025. The separate EmailWorker configuration and delivery pipeline are unchanged.

`POST /api/v1/notifications/send` requires an Admin token and a valid `ToEmail` form field. Product announcements remain opt-in through `Notifications__ProductAnnouncementRecipient` (or `Notifications__Smtp__ProductAnnouncementRecipient`); no personal recipient is built in.

Product creation requires an image; updates may omit it to retain the existing image. Both validators and the persistence boundary check the 5 MB limit, extension allowlist (`.jpg`, `.jpeg`, `.png`, `.webp`) and matching file signatures. Saved filenames contain a generated GUID and validated extension only. Rejected uploads never become public files. Security headers are set with `OnStarting`: `nosniff`, frame denial, `no-referrer`, and a Permissions Policy disabling camera, microphone and geolocation.

### Requirement 1 verification

The C# checks use application dependencies already present in the solution, with no new testing framework. Run from the repository root:

```powershell
dotnet build
dotnet run --project tests/requirement-1/Requirement1.Checks.csproj
npm.cmd --prefix frontend/ecommerce-store test
npm.cmd --prefix frontend/ecommerce-store run build
```

For a running, migrated stack, supply Admin and Customer tokens from login and run the HTTP checks. They use reads and rejected requests, check canonical and legacy routes, invalid images, JWT/role authorization, BOLA, OpenAPI, headers, correlation, SignalR query tokens and the shared auth rate limit. HTTP BOLA uses an existing order owned by someone other than the supplied Customer (or `OTHER_ORDER_ID`); it reports a skip if no fixture exists. C# authorization checks always cover owner/other/Admin. Run this separately from load tests because it intentionally consumes the client's auth-rate-limit window.

```powershell
$env:API = 'http://localhost:5169'
$env:ADMIN_TOKEN = '<Admin token>'
$env:CUSTOMER_TOKEN = '<Customer token>'
node tests/requirement-1/http-check.mjs
```

For a local Development API only, `DEV_SIGN_TOKENS=1` can generate test tokens with the dev key; use `JWT_KEY`, `JWT_ISSUER`, and `JWT_AUDIENCE` to match custom local settings. This mode also checks expired tokens, wrong issuer/audience and invalid subject IDs. Never enable the dev signing key in a deployed environment.

Individual manual checks (PowerShell; replace `OTHER_ORDER_ID` with an existing other-customer order ID):

```powershell
# 401, with application/problem+json and correlationId
curl.exe -i "$env:API/api/v1/products"
# 403: function-level authorization (BFLA)
curl.exe -i -X POST "$env:API/api/v1/notifications/send" -H "Authorization: Bearer $env:CUSTOMER_TOKEN"
# 403: resource ownership (BOLA); the same call with ADMIN_TOKEN succeeds
curl.exe -i "$env:API/api/v1/orders/$env:OTHER_ORDER_ID" -H "Authorization: Bearer $env:CUSTOMER_TOKEN"
# 400: spoofed/unsupported image; README is deliberately not an image
curl.exe -i "$env:API/api/v1/products" -H "Authorization: Bearer $env:ADMIN_TOKEN" -F 'Name=Rejected' -F 'Description=Rejected' -F 'Price=1' -F 'Category=Home' -F 'AvailableQuantity=1' -F 'Image=@README.md;filename=spoof.png'
# After a quiet 10-second window: first five invalid auth requests return 400, then 429 + Retry-After
1..6 | ForEach-Object { curl.exe -i "$env:API/api/v1/users/login" -H 'Content-Type: application/json' --data '{}' }
```

### Requirement 1 changed files

Inventory relative to Git HEAD, including earlier local fixes retained during this audit. Paths in each row are relative to its prefix. The earlier local `src/Shared/JwtConfiguration.cs` helper was replaced by `JwtOptions` and removed.

| Module / prefix | Files (created / modified / deleted) |
|---|---|
| Shared `src/Shared/` | `Controller/BaseController.cs` (modified); `GlobalExceptionHandler.cs` (modified); `Http/RedisAuthRateLimiterMiddleware.cs` (modified); `Http/ApiProblem.cs` (created); `JwtOptions.cs` (created); `Results/Error.cs` (created); `Results/ErrorType.cs` (created); `Results/Result.cs` (created) |
| Host `src/Host/` | `Program.cs` (modified); `appsettings.json` (modified) |
| Users `src/Modules/Users/` | `Class1.cs` (deleted); `Controllers/UsersController.cs` (modified); `Decorators/LoggingAuthServiceDecorator.cs` (modified); `Entities/AdminProfile.cs` (modified); `Entities/User.cs` (modified); `Interfaces/IAuthService.cs` (modified); `Modules.Users.csproj` (modified); `Services/AuthService.cs` (modified) |
| Products `src/Modules/Products/` | `Controllers/ProductsController.cs` (modified); `Decorators/LoggingProductServiceDecorator.cs` (modified); `Interfaces/IProductService.cs` (modified); `Services/ProductService.cs` (modified); `Validators/CreateProductRequestValidator.cs` (modified); `Validators/UpdateProductRequestValidator.cs` (modified); `Validation/ProductImage.cs` (created) |
| Orders `src/Modules/Orders/` | `Controllers/OrdersController.cs` (modified); `Decorators/LoggingOrderServiceDecorator.cs` (modified); `Interfaces/IOrderService.cs` (modified); `OrdersModuleExtensions.cs` (modified); `Services/OrderService.cs` (modified); `Authorization/OrderOwnerOrAdminHandler.cs` (created); `Authorization/OrderOwnerOrAdminRequirement.cs` (created) |
| Notifications `src/Modules/Notifications/` | `Contracts/NotificationContracts.cs` (modified); `Controllers/NotificationsController.cs` (modified); `Decorators/LoggingNotificationServiceDecorator.cs` (modified); `NotificationsModuleExtensions.cs` (modified); `ProductCreatedEventHandler.cs` (modified); `Services/NotificationService.cs` (modified); `SmtpOptions.cs` (created) |
| Frontend `frontend/ecommerce-store/` | `scripts/last-piece.mjs` (modified); `src/services/apiClient.js` (modified); `src/services/authService.js` (modified); `src/services/productService.js` (modified); `tests/services.test.mjs` (modified) |
| Verification scripts `tests/` | `load/load.js` (modified); `test-5/lib.mjs` (modified); `test-5/load.js` (modified); `test-5/ratelimit.mjs` (modified); `test-6/lib.mjs` (modified); `test-6/load.js` (modified); `test-6/secrets-check.mjs` (modified); `requirement-1/Program.cs` (created); `requirement-1/Requirement1.Checks.csproj` (created); `requirement-1/http-check.mjs` (created) |
| Solution and deployment (repository root) | `ECommercePlatform.slnx` (modified); `README.md` (modified); `docker-compose.yml` (modified) |

### Requirement 1 Arabic report and Apache JMeter

[Arabic report with code explanations and before/after evidence](docs/requirement-1-report.ar.html), [repository Markdown edition](docs/requirement-1-report.ar.md), [JMeter security plan](tests/jmeter/requirement-1-security.jmx), and [JMeter performance plan](tests/jmeter/requirement-1-performance.jmx). The report includes measured results and run commands. Security-contract compliance and speed are reported separately; the short local benchmark does not establish a general speed improvement.
