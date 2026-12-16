# تقرير تعديلات المتطلب الأول: تصميم API والأمان

المشروع: `distributed-ecommerce-platform` — .NET 10، React، خدمة مخزون Node.js/gRPC، وDocker Compose.

التاريخ: 15 كانون الأول 2026، وفق توقيت دمشق. المرجع قبل التعديل هو commit `584b389f97f9c4b39ddf6cd0e5688a9789bc400e`؛ وبعد التعديل هو الكود المحلي الحالي غير المثبّت بـcommit. تشمل المقارنة تعديلات المتطلب الأول من مرحلتي الإصلاح وإعادة الهيكلة، لا تاريخ تطوير المشروع كله.

هذا التقرير يشرح سبب كل تغيير، الكود الجديد، أثره على المستدعين، نتائج الفحص، وكيفية تطبيق الاختبارات عملياً في Apache JMeter. قيم الأسرار القديمة محجوبة ولا يعيد التقرير نشرها.

## 1. النتيجة الأساسية وحدود نسبة التحسين

التحسين الأساسي هو توحيد عقد الأخطاء، إغلاق مسار إرسال البريد أمام غير المسؤول، منع الصور غير المسموحة، والتحقق من إعدادات JWT عند التشغيل. أضيفت بنية نتائج typed وصلاحيات مبنية على مورد الطلب. بقيت أجسام الردود الناجحة دون غلاف جديد، وبقيت aliases للمسارات القديمة.

قياس السرعة منفصل عن قياس المطابقة. نجاح اختبارات الأمان لا يعني أن التطبيق أصبح أسرع بالنسبة نفسها، ولا يمكن تحويل عدد الملفات المعدّلة إلى نسبة جودة شاملة. نتائج JMeter أدناه فعلية، بما فيها أي تراجع أو فرق صغير لا يكفي لإثبات تحسّن مستقر.

<!-- RESULTS:BEGIN -->
| مقياس فعلي | قبل | بعد | تفسير النتيجة |
|---|---|---|---|
| مطابقة الحالة كاملة، status وschema والترويسات | 0/32 | 32/32 | +100 نقطة مئوية ضمن العقد المختبر فقط |
| كود HTTP المتوقع وحده | 17/32، أي 53.125% | 32/32، أي 100% | +46.875 نقطة مئوية؛ يشمل توجيه المسارات أيضاً |
| ProblemDetails المستوفي لكل الحقول والترويسات الخاصة به | 0/30 | 30/30 | ليس معناه أن النسخة القديمة لم تستعمل ProblemDetails في أي موضع |
| مجموعة الترويسات المطلوبة كاملة | 0/32 | 32/32 | الترويسات الجديدة تدخل في هذا الفحص |
| فحوص C# الحالية | مشروع الفحص لم يكن موجوداً | 31/31 | لا تُحسب نسبة زيادة من أساس صفر |
| اختبارات frontend | 19/19 | 22/22 | +3 حالات، أي +15.79% في العدد |
| تحذيرات compilation المحددة | 6 | 0 | انخفاض 100%؛ NuGet audit مستبعد من هذا العدد |
| أخطاء قراءات الأداء | 0/1500 | 0/1500 | جميع العينات المقاسة ناجحة |
| وسيط متوسط زمن الجولة، ms | 7.556 | 7.708 | تراجع مقاس 2.01% |
| وسيط p50 للجولات، ms | 7.000 | 8.000 | تراجع مقاس 14.29% |
| وسيط p95 للجولات، ms | 9.000 | 9.000 | دون تغير مقاس |
| وسيط p99 للجولات، ms | 13.000 | 11.000 | تحسن مقاس 15.38% |
| وسيط throughput، طلب/ثانية | 222.618 | 223.015 | تحسن مقاس 0.18% |

الأرقام الصغيرة والفروق بين percentiles متأثرة بعينة قصيرة ودقة التسجيل بالميلي ثانية. ارتفاع p50 من 7 إلى 8ms لا يبرر تعميم تراجع 14.29% على النظام كله، كما أن تحسّن p99 من 13 إلى 11ms لا يبرر تعميم تسريع 15.38% عليه. لا يوجد دليل كافٍ هنا على تسريع عام.

### الجولات الأصلية

| الجولة | العينات | متوسط ms | p50 ms | p95 ms | p99 ms | طلب/ثانية | فشل |
|---|---|---|---|---|---|---|---|
| قبل 1 | 500 | 9.494 | 9 | 12 | 24 | 217.865 | 0 |
| قبل 2 | 500 | 7.556 | 7 | 9 | 13 | 222.618 | 0 |
| قبل 3 | 500 | 7.224 | 7 | 9 | 10 | 225.938 | 0 |
| بعد 1 | 500 | 9.026 | 9 | 11 | 15 | 217.770 | 0 |
| بعد 2 | 500 | 7.708 | 8 | 9 | 11 | 223.015 | 0 |
| بعد 3 | 500 | 7.314 | 7 | 9 | 10 | 224.517 | 0 |
<!-- RESULTS:END -->

## 2. منهج المقارنة وما يدخل في نطاق التقرير

أُخرجت نسخة مستقلة من Git HEAD داخل مجلد تشغيل مؤقت، وبُنيت دون تبديل فرع العمل أو تعديل ملفات التطبيق الأصلية. شُغّلت النسخة السابقة على المنفذ `5180` والنسخة الحالية على `5181` خلال القياس فقط. استعملتا إعداد Development نفسه، قاعدة البيانات والـread replica وRedis نفسها، وإعدادات الكاش نفسها. عُطّل اتصال RabbitMQ في العمليتين المعزولتين بالقدر نفسه لمنع استهلاك رسائل أو نشرها خلال اختبارات القراءة.

أثبت فحص SHA-256 أن جسم استجابة قائمة الطلبات المستخدم للمقارنة متطابق حرفياً بين النسختين. كانت العينة تتضمن ثلاثة طلبات و`hasNextPage=false`. طلب الأداء هو `GET /api/v1/orders?page=1&pageSize=20`، وليس طلباً يختلف نجاحه بين النسختين.

لكل نسخة ثلاث جولات؛ في كل جولة 30 طلب إحماء مستبعدة من الحساب، ثم 10 مستخدمين متزامنين × 50 تكراراً = 500 طلب مقاس. الترتيب متوازن: قبل، بعد، بعد، قبل، قبل، بعد. استُخدم وسيط قيم الجولات، وnearest-rank لحساب percentiles. إجمالي الطلبات المقاسة للأداء 3000، والإحماء 180. تهيئة JMeter ليست عينة أداء.

هذا قياس استكشافي قصير على جهاز واحد وبناء Debug، وليس اختبار سعة إنتاجية أو دليلاً إحصائياً على فرق صغير. Ramp-up مدته ثانيتان داخل الفترة المقاسة يؤثر بقوة على throughput في هذه الجولات القصيرة. الجولات أطول من ذلك وبناء Release وبيئة ثابتة لازمة لاستنتاج سعة أو فروق صغيرة بثقة. لا يشمل قياس قبل/بعد كلفة Nginx، ولا إرسال بريد، ولا إنشاء طلبات شراء، ولا قياس واجهة React أو render في المتصفح.

كان هناك تعديل في `inventory-service/package-lock.json` وصورة جديدة ضمن `src/Host/wwwroot/images/` لم ننشئهما في الإصلاح السابق؛ استُبعدا من نسبة التغييرات المنسوبة للعمل. لم تُجرَ إعادة كتابة لتاريخ Git، ولم يُنشأ commit أو نشر للتعديلات.

## 3. مقارنة شاملة قبل وبعد

| المجال | قبل التعديل | بعد التعديل | الأثر العملي |
|---|---|---|---|
| نتائج الخدمات | tuples في المصادقة والطلبات، وnull أو exceptions في المنتجات | `Result<T>` مع `Error` و`ErrorType` | المستدعي يعرف هل النتيجة نجاح أو خطأ وما نوعه دون تحليل نص الرسالة |
| أخطاء API | خليط من `Message` وProblemDetails وردود فارغة | عقد RFC 9457 موحّد مع correlationId | يمكن للواجهة والاختبارات استعمال محلّل أخطاء واحد |
| الإشعارات اليدوية | لم يكن هناك قيد Admin على الكنترولر | `[Authorize(Roles = "Admin")]` | 401 للمجهول و403 للزبون قبل تنفيذ الإرسال |
| البريد | عناوين شخصية وإعداد SMTP وكلمة مرور ضمن المصدر | `IOptions<SmtpOptions>`، وToEmail إلزامي | فصل بيانات النشر عن منطق العمل ومنع الوجهة الافتراضية الشخصية |
| JWT | مفتاح fallback قد يُستعمل خارج Development؛ issuer/audience غير مفحوصين | خيارات متحقّق منها عند البدء مع issuer/audience/lifetime | يفشل التشغيل بإعداد مفتاح ناقص أو قصير، وتُرفض التوكنات الموجّهة لجهة أخرى |
| السياسة الافتراضية | الاعتماد على وضع Authorize في كل مورد | FallbackPolicy تطلب مصادقة، والاستثناءات صريحة | يقل احتمال نسيان حماية endpoint جديد |
| ملكية الطلب | شرط inline يفحص المالك أو Admin | Resource-based authorization handler | القاعدة نفسها أصبحت مستقلة وقابلة لإعادة الاستعمال والفحص |
| صلاحيات المنتجات والطلبات | معظم قيود Admin/Customer موجودة أصلاً | بقيت القيود مع فحوص رجعية | هذه حماية محفوظة؛ لا يُنسب إنشاؤها كله للتعديل الجديد |
| مسارات Users | `/api/users/*` فقط | `/api/v1/users/*` مع aliases قديمة | اتساق versioning دون كسر السكربتات القديمة |
| إنشاء منتج | `/api/v1/products/CreateProduct` | `/api/v1/products` مع alias | اسم مورد REST، دون إلزام كل عميل قديم بالترقية فوراً |
| إنشاء مستخدم | `CreatedAtAction` يشير إلى Login | 201 وجسم المصادقة دون Location مضلّل | تسجيل الدخول ليس عنوان مورد مستخدم أنشئ للتو |
| رفع الصور | Create يفحص وجود صورة؛ اسم الحفظ يحتوي اسم العميل | حد 5MB، امتداد وتوقيع محتوى، واسم GUID | رفض HTML/SVG والامتداد المزوّر، وعدم إدخال اسم العميل في مسار الحفظ |
| تعطل المخزون | قد يظهر كمخزون صفر في القراءة أو exception 500 عند الإنشاء | `Unavailable` يترجم إلى 503 | الفصل بين انعدام الكمية وتعذر قراءة الكمية |
| نقص المخزون | غالباً 400 مع نص خطأ | 409 مع الحفاظ على نص النقص الذي تقرؤه السلة | خطأ conflict واضح مع بقاء رسالة المنتج والكمية قابلة للتحليل |
| rate limit | المسار القديم لتسجيل الدخول مغطى موزّعاً، والتغطية الأخرى تعتمد على المحدد المحلي | تحديد المشغّل من endpoint وغطاء canonical/legacy للتسجيل والدخول | aliases لا توفر عدّادات مستقلة للالتفاف على الحد |
| الترويسات | nosniff وDENY مع كتابة مبكرة | OnStarting مع Referrer وPermissions Policy | تبقى الترويسات على الردود الناجحة والأخطاء |
| Swagger | تحذيرات AddMvc وApiExplorer، وversion placeholders | AddMvc وApiExplorer ومسارات lowercase | توثيق `/api/v1/...` قابل للتجربة مباشرة |
| كيانات Users | تحذير حجب CreatedAt وثلاثة nullable warnings | استعمال CreatedAt الموروث وتهيئة EF صريحة | اختفاء تحذيرات الكيانات دون تغيير مخطط قاعدة البيانات |

## 4. شرح ErrorType وError وResult من الصفر

### ErrorType.cs

الـenum يحصر الأخطاء المتوقعة بست فئات. لا يُرسل enum مباشرة للعميل؛ يفهمه التطبيق ويحوّله إلى HTTP status في مكان واحد.

| ErrorType | HTTP | متى يُستعمل |
|---|---|---|
| Validation | 400 | قيمة أو صفحة أو صورة غير صحيحة |
| Unauthorized | 401 | فشل تسجيل الدخول أو غياب هوية صالحة |
| Forbidden | 403 | هوية صحيحة دون إذن على العملية أو المورد |
| NotFound | 404 | طلب أو منتج غير موجود |
| Conflict | 409 | بريد مكرر أو تعارض مخزون |
| Unavailable | 503 | تعذر الاعتماد على خدمة المخزون |

### Error.cs

`Error` هو `sealed record` غير قابل لتغيير خصائصه positional بعد إنشائه. يحمل `Type` و`Title` و`Detail`. الدوال مثل `Error.Conflict(detail)` توفّر عنواناً ونوعاً ثابتين، بينما تترك التفاصيل المناسبة لمنطق الخدمة. لا تُستخدم حالة HTTP وحدها لاستنتاج معنى الخطأ من نص حر.

```csharp
return Result<AuthResponse>.Failure(
    Error.Conflict("Email is already registered."));
```

### Result.cs

`Result<T>` كلاس مغلق constructors فيه private. `Success(value)` ينتج حالة نجاح، و`Failure(error)` ينتج حالة فشل. `_value` و`_error` حقول readonly، و`IsSuccess` property للقراءة فقط.

<!-- RESULT-CODE:BEGIN -->
```csharp
namespace Shared.Results;

public sealed class Result<T>
{
    private readonly T? _value;
    private readonly Error? _error;

    private Result(T value) { IsSuccess = true; _value = value; }
    private Result(Error error) { _error = error ?? throw new ArgumentNullException(nameof(error)); }

    public bool IsSuccess { get; }
    public T Value => IsSuccess ? _value! : throw new InvalidOperationException("A failed result has no value.");
    public Error Error => !IsSuccess ? _error! : throw new InvalidOperationException("A successful result has no error.");
    public static Result<T> Success(T value) => new(value);
    public static Result<T> Failure(Error error) => new(error);
}
```
<!-- RESULT-CODE:END -->

في النجاح تُقرأ `Value` فقط، وفي الفشل تُقرأ `Error` فقط. الوصول للخاصية غير المناسبة يرمي `InvalidOperationException` لاكتشاف خطأ برمجي في المستدعي؛ هذا مختلف عن رمي exception عند كل خطأ تجاري متوقع. `Failure(null)` ممنوع. هناك استعمال داخلي صحيح لـ`Result<string?>.Success(null)` عند عدم تقديم صورة في تحديث منتج، لذلك لا يُفسّر null وحده على أنه فشل.

قبل: يفك الكنترولر `(success, data, error)`، أو يستنتج NotFound من null. بعد: يفحص `IsSuccess`، ثم يقرأ الطرف المناسب. قيمة `T` تحدد شكل النجاح في وقت الترجمة، ونوع Error يحدد ترجمة الفشل.

## 5. كيف يتحول Result إلى رد HTTP

`BaseController.ToActionResult<T>` يعيد `Ok(result.Value)` عند النجاح، لذلك لم يُضف كائن Result أو حقول IsSuccess إلى JSON الذي تعتمد عليه React. عند الفشل يستدعي `ApiProblem.StatusCode` ويستعمل Title وDetail من Error.

```csharp
protected IActionResult ToActionResult<T>(Result<T> result)
{
    if (result.IsSuccess) return Ok(result.Value);
    return ProblemResponse(ApiProblem.StatusCode(result.Error.Type),
        result.Error.Title, result.Error.Detail);
}
```

عمليات الإنشاء تحتفظ بـ201: يفحص الكنترولر النجاح أولاً ويعيد CreatedAtAction للمنتج والطلب، أو 201 مباشراً للتسجيل؛ أما الفشل فيمر بالمحوّل نفسه. لا تُختزل كل العمليات إلى 200 لمجرد وجود helper موحّد.

`ApiProblem.Create` يضع `type=about:blank` و`status` و`title` و`detail` و`instance` وهو path دون query string. يضيف `correlationId` من سياق الطلب، ويكتبه JsonSerializer كحقل أعلى JSON وفق أسلوب extensions في ProblemDetails. `WriteAsync` يحدد `application/problem+json` للميدلوير والـexception handler.

```json
{
  "type": "about:blank",
  "title": "Forbidden",
  "status": 403,
  "detail": "You can only view your own orders.",
  "instance": "/api/v1/orders/ORDER_ID",
  "correlationId": "jmeter-requirement-1"
}
```

التحقق الآلي من ModelState وFluentValidation يضيف `errors` كخريطة اسم الحقل إلى رسائله، دون الاستغناء عن الحقول العامة. `UseStatusCodePages` يغطي الردود الفارغة كـ404/405. أحداث JWT تكتب 401/403 صراحة، ومحدد المعدل يكتب 429، وGlobalExceptionHandler يكتب 500 آمناً. لا تعني معالجة الفئات الست أن 429 و500 اختفتا؛ هاتان حالتا بنية تحتية خارج ErrorType التجاري.

## 6. المصادقة وخيارات JWT

أصبح `AuthService` و`IAuthService` والـlogging decorator يعيدون `Task<Result<AuthResponse>>`. البريد المكرر Conflict، والبيانات الخاطئة Unauthorized، والنجاح هو AuthResponse المعتاد. بقي hashing بكلمة المرور عبر BCrypt، وتعيين دور Customer في التسجيل، ونشر حدث تسجيل المستخدم كما كان.

يعتمد AuthService الآن على `IOptions<JwtOptions>` بدلاً من مفتاح ثابت داخله. ويستخدم المفتاح نفسه في إصدار التوكن والتحقق منه في Program. التوقيع يستعمل UTF-8 وHS256، والتوكن يضم issuer وaudience ووقت الانتهاء المحدد بالدقائق.

| خيار | القيمة الافتراضية / قاعدة التحقق |
|---|---|
| `Jwt:Key` | فارغ في options؛ 32 حرفاً على الأقل؛ fallback معروف فقط عند Development ومفتاح غير معطى |
| `Jwt:Issuer` | `ecommerce-api`، ولا يقبل قيمة بيضاء |
| `Jwt:Audience` | `ecommerce-clients`، ولا يقبل قيمة بيضاء |
| `Jwt:ExpirationMinutes` | 120، والمجال المقبول 1 إلى 1440 |

ترتيب `BindConfiguration → PostConfigure → Validate → ValidateOnStart` يعني ربط الإعدادات، إضافة default التطوير عند الحاجة، ثم فحصها قبل قبول الخدمة للطلبات. `ValidateOnStart` يرمي OptionsValidationException عند الفشل. تم بالفعل التحقق من رفض تشغيل Production دون مفتاح وبمفتاح قصير في مرحلة الإصلاح.

`ValidateIssuer` و`ValidateAudience` صارا true. `ValidateLifetime=true` و`ClockSkew=0` كانا موجودين وأُبقيا. `OnTokenValidated` يرفض subject لا يمكن قراءته كـGuid قبل أن يصل إلى Guid.Parse في منطق الطلبات. نتيجة ذلك تحتاج التوكنات الصادرة قبل إدراج issuer/audience إلى تسجيل دخول جديد؛ هذه نتيجة مقصودة لتقوية التحقق، وليست دعوى أن كل توكن قديم سيبقى صالحاً.

`OnMessageReceived` بقي يقبل `access_token` في query على `/hubs` فقط حتى يعمل SignalR. وضع التوكن في query لواجهات REST لا يقوم مقام Authorization header. لا تُنسخ مفاتيح الإنتاج أو التوكنات إلى تقارير JMeter.

## 7. الصلاحيات الافتراضية وصلاحيات الطلب

`FallbackPolicy` تتطلب مستخدماً مسجلاً لأي endpoint لا يحدد سياسة خاصة. Login وRegister عليهما AllowAnonymous صريح، ويشمل ذلك المسارين canonical والقديم لأنهما يوجهان إلى الـaction نفسه. Swagger داخل Development وstatic files تسبقان المصادقة في pipeline. `/metrics` معلّم AllowAnonymous داخلياً؛ حجب الوصول الخارجي له يقع في Nginx.

القيود التجارية محفوظة: إنشاء الطلب Customer؛ تغيير الحالة Admin؛ إنشاء/تعديل المنتج Admin؛ إرسال الإشعارات Admin. معاني 401 و403 مفصولة: الأول لهوية غائبة/غير صالحة، والثاني لهوية صالحة دون إذن.

`OrderOwnerOrAdminRequirement` يمثل الشرط. `OrderOwnerOrAdminHandler` يستقبل `OrderResponse` ويتحقق أن المستخدم مصادق، ثم يسمح للـAdmin أو للـGuid المطابق لـresource.UserId. لا يوجد fallback يسمح عند غياب claim أو فشل parsing.

```csharp
var access = await authorization.AuthorizeAsync(
    User, result.Value, new OrderOwnerOrAdminRequirement());
```

في `OrdersController.GetOrder` تُحمّل النتيجة أولاً؛ إن كانت NotFound يعاد 404. وإلا تُفحص الصلاحية على المورد الفعلي، ويعاد 403 ProblemDetails للزبون الآخر. قبل التعديل كانت قاعدة المالك موجودة شرطاً inline؛ التحسين هنا هو فصلها وتنظيم فحصها، لا اكتشاف أن كل طلب كان متاحاً لكل مستخدم.

قائمة الطلبات بقيت مقيّدة بـUserId للزبون وتعرض الكل للـAdmin. الـhandler لا يستبدل هذا الفلتر على القائمة.

## 8. خدمات الطلبات والحفاظ على المعاملات والـOutbox

جميع دوال IOrderService والـdecorator والخدمة أصبحت typed، بما فيها القائمة. المنتج المفقود في طلب الشراء NotFound، ونقص المخزون Conflict، وانقطاع gRPC Unavailable. بقي نص نقص المخزون من نمط `Insufficient stock for 'name'. Requested: N, Available: M.` حتى تستمر السلة في معرفة المنتج والكمية المتاحة.

حجز كل عناصر الطلب ما زال نداء gRPC واحداً مع OrderId كمفتاح idempotency. عند timeout أو RpcException يستدعي الكود ReleaseOrder بشكل دفاعي لأن الحجز قد يكون نُفّذ قبل ضياع الرد. حفظ الطلب ورسالة Outbox ما زالا في معاملة قاعدة البيانات نفسها، ثم يُستدعى OutboxSignal للإيقاظ السريع. عند فشل الحفظ يبقى تحرير الحجز، لكن يعاد رمي الخطأ غير المتوقع للـglobal handler ليخرج 500 بدلاً من تصنيفه 400 خطأ عميل.

`GetOrder` و`GetOrders` ما زالا يستعملان ReadRouter والسياق المقروء والـprimary وفق سياسة read-your-writes. لم تتبدل بنية Outbox أو routing keys أو عقود الرسائل أو payloads التي يتوقعها EmailWorker وSignalR. عند تعديل الحالة يُستخدم TryParse وIsDefined بدلاً من افتراض أن الخدمة لا تستدعى إلا بعد validator، ولا يُنشر حدث عند تكرار الحالة نفسها.

## 9. خدمات المنتجات والتحقق من الصور

`IProductService` وProductService والـdecorator تعيد Result لكل من الإنشاء والتعديل والتفصيل والقائمة. المنتج المفقود NotFound، وفشل التهيئة التجارية Conflict، وتعذر gRPC Unavailable. عُزلت أخطاء المجال المتوقعة عن exceptions غير المتوقعة في التخزين.

القراءة من ProductRepository والـcaching decorator بقيت كما هي؛ المخزون الحي يُقرأ بنداء gRPC منفرد أو batch للقائمة. عند تعذر المخزون أصبح الرد 503 بدلاً من تخمين AvailableQuantity=0. هذا تغيير معلن في السلوك عند التعطل، والواجهة تتعامل مع 503 على أنه unavailable. ليست كل قيمة صفر دليلاً على فشل، ولا ينبغي إظهار نفاد مخزون لم تتم قراءته.

`ProductImage.IsValid` يطبّق ثلاث طبقات معاً:

1. الحجم أكبر من صفر ولا يتجاوز `5 * 1024 * 1024` bytes، أي 5 MiB التي تسميها الرسائل 5 MB.
2. الامتداد بعد تحويله إلى lowercase يجب أن يكون jpg أو jpeg أو png أو webp.
3. محتوى الملف يطابق توقيع الامتداد: JPEG يبدأ FF D8 FF؛ PNG يطابق التوقيع الكامل من 8 bytes؛ WebP يبدأ RIFF ثم WEBP عند offset 8.

CreateProductRequestValidator يطلب صورة ويطبّق الفحص مع Cascade Stop، أما UpdateProductRequestValidator فيسمح بعدم إعطاء صورة ويطبق الفحص إن أعطيت. لا تكفي قيمة Content-Type التي يكتبها العميل، ولا مجرد تسمية الملف png.

`SaveImageAsync` يفحص مرة أخرى عند حد الحفظ لحماية الاستدعاءات التي قد تتجاوز MVC. اسم الحفظ يصبح GUID مع الامتداد المتحقق منه فقط. الاسم الأصلي يُستخدم لمعرفة الامتداد، ولا يُدمج في اسم الملف أو مجلده.

```csharp
var fileName = $"{Guid.NewGuid()}{Path.GetExtension(image.FileName).ToLowerInvariant()}";
```

يُكتب الملف بـCreateNew ويُنسخ على دفعات مع عدّ bytes فعلي. إذا تجاوز المنقول الحد أو الطول المعلن، أو خالفه، يُحذف الملف الجزئي وتعود Validation. عند فشل قاعدة البيانات تُنظّف الصورة الجديدة قبل إعادة رمي الخطأ؛ وعند تعطل تهيئة المخزون يُزال المنتج عبر مسار rollback وتُحذف صورته الجديدة. تحديث المنتج يفحص المخزون قبل تعديل البيانات المحفوظة.

هذا فحص نوع وحجم وتوقيع، وليس فاحص برمجيات خبيثة أو إعادة ترميز كاملة للصورة. لذلك لا تصح عبارة «كل ملف يمر بهذا الفحص آمن تماماً». لم يُضف image decoder أو antivirus أو مكتبة NuGet جديدة لهذا الغرض.

## 10. الإشعارات وخيارات SMTP

NotificationsController مؤمّن بدور Admin. عقد SendEmailRequest يتطلب ToEmail صحيحاً عبر Required وEmailAddress، ويزيل عنوان الاستقبال الاحتياطي الشخصي. استجابة النجاح تستمر بإرجاع Message وSender وRecipient، لكن Sender يأتي من options.

SmtpOptions يربط Host وPort وFromAddress وEnableSsl وUserName وPassword والوجهة الاختيارية للإعلانات. alias باسم From يدعم إعداد Smtp:From السابق. IsValid يفحص المضيف والمنفذ وصحة عنوان المرسل ووجود كلمة المرور عند ضبط username وصحة وجهة الإعلان إن ضُبطت. الخيارات تسجّل بـValidateOnStart.

أولوية الإعداد: Email أولاً، ثم Smtp القديم، ثم Notifications:Smtp بأعلى أولوية. `Email:Security=None` يعطل STARTTLS في هذه الخدمة، والقيم الأخرى تفعّله؛ هذا تكييف لـSystem.Net.Mail، وليس ادعاء دعم جميع أوضاع MailKit كـimplicit TLS. EmailWorker ما زال يملك نظام إرسال مستقل ولم يُستبدل.

NotificationService يعتمد IOptions ويهيئ SmtpClient من الإعدادات، ولا يستعمل Windows default credentials. يضيف NetworkCredential فقط عند وجود username. الرسالة والعميل كلاهما يُغلقان بـusing. تغيّر logging decorator ليعلن نجاح الإرسال بعد اكتماله فعلاً. ProductCreatedEventHandler يقرأ وجهة الإعلان من options، ويتجاوز الإرسال عند عدم ضبطها؛ لا يختار شخصاً افتراضياً.

appsettings المحلي يربط البريد بـMailpit على localhost:1025، وCompose يمرر mailpit:1025 لنسخ API، دون تغيير متغيرات EmailWorker. أي كلمة مرور SMTP ينبغي أن تأتي من بيئة التشغيل أو user secrets.

إزالة السر من ملفات العمل لا تزيل نسخته القديمة من تاريخ Git. لذلك تُذكر هنا حقيقة وجود اعتماد SMTP سابق محجوب، ويجب إلغاء ذلك الاعتماد عند مزود البريد إن لم يكن أُلغي؛ لم تُعد كتابة history في هذا العمل.

## 11. المسارات النهائية والتوافق

| العملية | المسار canonical | التوافق أو الصلاحية |
|---|---|---|
| التسجيل | POST /api/v1/users/register | alias: /api/users/register؛ anonymous؛ نجاح 201 |
| الدخول | POST /api/v1/users/login | alias: /api/users/login؛ anonymous |
| إنشاء منتج | POST /api/v1/products | alias: /api/v1/products/CreateProduct؛ Admin |
| قائمة المنتجات | GET /api/v1/products | مستخدم مسجل؛ ETag محفوظ |
| منتج واحد | GET /api/v1/products/{id} | مستخدم مسجل؛ ETag محفوظ |
| تحديث منتج | PUT /api/v1/products/{id} | Admin |
| البحث القديم | POST /api/v1/products/search | محفوظ كما هو |
| إنشاء طلب | POST /api/v1/orders | Customer |
| قائمة الطلبات | GET /api/v1/orders | القائمة مفلترة حسب الدور والمالك |
| طلب واحد | GET /api/v1/orders/{id} | مالك أو Admin |
| حالة الطلب | PATCH /api/v1/orders/{id}/status | Admin |
| إرسال بريد | POST /api/v1/notifications/send | Admin وmultipart form |

أضيف ApiVersion(1.0) إلى Users ومرجع Asp.Versioning.Mvc 10.2.1 لمشروعه. AddMvc يفعّل دعم MVC للإصدار، وAddApiExplorer مع GroupNameFormat وSubstituteApiVersionInUrl يجعل Swagger يعرض v1 دون placeholder. مسارات الكنترولرات أصبحت lowercase صراحة، مع بقاء المطابقة السابقة غير حساسة لحالة الأحرف في التوجيه المعتاد.

لم يتغير اسم حقول AuthResponse أو ProductResponse أو OrderResponse، ولم يضف Result غلافاً لشكل JSON. aliases تسمح للسكربتات الخارجية القديمة بالاستمرار، بينما نُقلت المستدعيّات المعروفة إلى canonical.

## 12. rate limiting والترويسات وترتيب pipeline

RedisAuthRateLimiterMiddleware يستعمل counter مشترَكاً بحسب client IP ونافذة 10 ثوان وحد 5 محاولات. Lua تجمع INCR وPEXPIRE وPTTL ذريّاً لتفادي سباق إنشاء العدّاد. هذه البنية كانت موجودة وأُبقيت؛ التعديل في التغطية والعقد والاستجابة.

يفحص الكود الـControllerActionDescriptor للـendpoint المحلول، حتى لا تؤدي كتابة إصدار مكافئ إلى تجاوز حد Redis، مع fallback للمسارات المعروفة القديمة والجديدة وv1.0. `UseRouting` قبل المحدد يوفر metadata المطلوبة. Return 429 يتضمن Retry-After موجباً وProblemDetails. عند RedisException أو Timeout يبقى التحذير والرجوع للمحدد المحلي per-instance؛ هذا fallback لا يَعِد بحد عالمي صارم أثناء تعطل Redis.

الترويسات الأربع تُكتب داخل Response.OnStarting: X-Content-Type-Options=nosniff، وX-Frame-Options=DENY، وReferrer-Policy=no-referrer، وPermissions-Policy تمنع camera/microphone/geolocation. أُزيل الاعتماد على X-XSS-Protection القديم ضمن هذه المجموعة. لا تُقدّم هذه الترويسات بديلاً عن التحقق أو سياسات المتصفح الأخرى.

```text
ForwardedHeaders → Correlation → instance/cache/read headers
→ security OnStarting → status pages / exception handler
→ Development Swagger → static files → routing
→ Redis auth limit → local fallback limit → authentication → authorization
→ controllers / hubs / internal metrics
```

أُبقي X-Cache وX-Db-Read وX-Instance-Id وX-Correlation-ID وETag، ومبادئ تمرير الـcorrelation إلى gRPC وHTTP والرسائل. لا ينسب التقرير بناء أنظمة الرصد والكاش والـreplica لهذا التعديل؛ جرى الحفاظ على نقاط ربطها.

## 13. React والسكربتات واختبارات الواجهة

ApiClient يقرأ أي content-type يحتوي json، فيشمل application/problem+json، ثم يبني ApiError من `detail ?? title ?? message` ويحتفظ بـerrors لعرض أخطاء الحقول. legacy message يبقى fallback. مفهوم unreachable لحالة 503 كان موجوداً وأُبقي، ويعمل الآن مع فشل المخزون typed.

authService يستخدم Users v1، وproductService يستخدم POST للـcollection. body الخاص بتحميل الصور بقي FormData حتى يختار المتصفح boundary، وليس JSON. لم يتغير timeout إنشاء المنتج.

services.test يضيف ثلاث حالات مقارنة مع HEAD: أولوية detail وحفظ أخطاء الحقول، وcanonical للمستدعيّات، وفحص parsing لجميع statuses المطلوبة. عدد اختبارات الواجهة ارتفع من 19 إلى 22؛ هذه زيادة في عدد الحالات وليست نسبة line coverage أو جودة شاملة.

last-piece ينشئ الصورة والمنتج كما كان، لكن يقبل 409 الحديث أو 400 القديم لرفض نقص المخزون، ويطبع detail ثم title ثم message. وُحّدت رسائل فشل الإعداد بالأسلوب نفسه. سكربتات load وtest-5 وtest-6 انتقلت للمسار canonical، ومساعدا login/getJson أصبحا يخرجان سبب الفشل من ProblemDetails بدلاً من إرجاع body خطأ كأنه بيانات نجاح.

## 14. الكود النظيف والتحذيرات

حُذف Class1.cs لأنه template لا دور له. حُذفت CreatedAt المعرفة مرة أخرى داخل User حتى تُستخدم خاصية BaseEntity القائمة أصلاً. Email وPasswordHash وDepartmentName تستعمل null! لتوضيح أن EF سيملؤها عند materialization، بينما constructors العامة تضبطها عند الإنشاء. null! إخبار للمترجم وليس فحص runtime ولا استبدالاً لقواعد الدومين.

أضيف مشروع فحوص Console ضمن solution بلا test framework خارجي. مرجع EF Relational في مشروع الفحص يطابق 10.0.14 المستعمل فعلياً في التطبيق، كي لا تتضارب assemblies الموروثة عبر Npgsql. لم يُجلب إصدار NuGet جديد من الشبكة؛ استُعمل cache المحلي الموجود.

النسخة الأصلية بنت دون أخطاء مع ستة تحذيرات كود: CS0108 واحد، وثلاثة CS8618، وAV0013 وAV0021. البناء المعزول الحالي يثبت زوال هذه التحذيرات. أُوقف NuGet audit في استعادة المقارنة المعزولة لتجنب الشبكة؛ لذلك الصفر هنا يتعلق بتحذيرات compilation، وليس شهادة بخلو الاعتماديات من الثغرات.

عند إعادة البناء على مسار الخرج الاعتيادي ظهر تعارض DLL مع API محلية مفتوحة عند المستخدم؛ أُعيد البناء في نسخة مصادر معزولة ونجح، دون إيقاف تلك الـAPI. التغييرات لم تعالج تنبيهات الاعتماديات الأمنية السابقة ومنها Microsoft.Bcl.Cryptography، ولا يصح إخفاؤها وراء نتيجة build ناجحة.

## 15. تطبيق Apache JMeter خطوة بخطوة

استُخدم Apache JMeter 5.6.3 المثبت محلياً وJava 21. الخطتان تستعملان HTTP Request وJSR223/Groovy المضمّن، دون plugins خارجية. ملفا JMX صالحان للفتح في GUI، لكن قياس الحمل أُجري بـnon-GUI وفق دليل Apache.

### خطة الأمان requirement-1-security.jmx

تحتوي setup لتهيئة التوكنات في الذاكرة، Thread Group بحالات الأمان، ثم مجموعة تسلسلية تنتظر 11 ثانية وتنفذ سبع محاولات بين login/register والـaliases. تحتاج حالة BOLA إلى OrderId موجود لمستخدم آخر؛ إذا لم يُعطَ OrderId لا يجوز اعتبار حالتي المورد مفحوستين في تشغيل جديد.

initialize.groovy يقرأ توكنات حقيقية من بيئة العملية، أو ينشئ توكنات تطوير فقط عند devTokens=1 الصريح. يضبط issuer/audience والتوقيع وsub، ويكوّن حالات expired/issuer/audience/sub الخاطئة. لا يتصل بخدمة دخول الإنتاج ولا يخزن credentials في ملف JMX.

assert-contract.groovy يتحقق من كود HTTP، schema وcontent-type، instance، تطابق correlationId، والترويسات. حالات 401/403/429 المتوقعة تُعتبر نجاحاً للفحص؛ JMeter يعتبر 4xx فشلاً افتراضياً، لذلك يُعاد تعريف success فقط بعد اجتياز جميع الشروط. CSV يحفظ status_ok وschema_ok وheaders_ok منفصلة كي لا نخفي أن النسخة القديمة كانت تحقق بعض الشروط.

prepare-upload.groovy يبني multipart فعلياً لملف PNG مزوّر وSVG وملف يتجاوز 5MiB، ويرسلها إلى PUT لمنتج GUID معروف أنه غير موجود؛ هذا يختبر validation قبل الوصول لمنطق الحفظ ويمنع إنشاء منتج أو كتابة صورة في النسخة الأصلية. لا تختبر هذه الخطة نجاح إنشاء منتج أو مضاد فيروسات.

### خطة الأداء requirement-1-performance.jmx

الإحماء منفصل عن عينات PERF. assert-performance.groovy يطلب 200 وitems وhasNextPage بالشكل الأصلي، حتى لا نقارن رفضاً سريعاً بنجاح بطيء. summarize.py يستبعد INFO وWARMUP، يحسب percentiles وthroughput من زمن أول عينة مقاسة إلى نهاية آخر عينة، ثم يحسب وسيط الجولات لكل مقياس.

### أوامر التشغيل من جذر المشروع

```powershell
$env:JMETER_HOME = 'C:/Users/techrepair/Downloads/apache-jmeter-5.6.3/apache-jmeter-5.6.3'

# تطوير محلي: اختر اسماً جديداً كي لا تستبدل أدلة تشغيل سابق
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/jmeter/run.ps1 -Mode Security -Api http://localhost:5169 -Label manual-security -OrderId '<other-customer-order-id>' -DevTokens

powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/jmeter/run.ps1 -Mode Performance -Api http://localhost:5169 -Label manual-performance -Threads 10 -Loops 50 -Warmup 30 -DevTokens
```

DevTokens مخصص لـlocalhost وDevelopment. لتشغيل ضد إعداد يعتمد توكنات حقيقية، اضبط JMETER_ADMIN_TOKEN وJMETER_CUSTOMER_TOKEN في بيئة العملية ثم احذف -DevTokens. إذا وُضع token حقيقي في بيئة العملية، يجب أن يملك Customer فعلاً هوية مختلفة عن صاحب OrderId المستخدم في اختبار BOLA.

```powershell
# الصيغة الأصلية لـJMeter، دون wrapper
& "$env:JMETER_HOME/bin/jmeter.bat" -n -t tests/jmeter/requirement-1-security.jmx -JscriptDir="$((Resolve-Path tests/jmeter).Path)" -Jhost=localhost -Jport=5169 -Jprotocol=http -JdevTokens=1 -JorderId='<other-customer-order-id>' -Jjmeter.save.saveservice.url=false -Jjmeter.save.saveservice.response_data=false -Jjmeter.save.saveservice.requestHeaders=false -Jjmeter.save.saveservice.responseHeaders=false -l security.jtl -e -o security-dashboard

# فتح الخطة في GUI: -n محذوف. اضبط properties نفسها قبل Start.
& "$env:JMETER_HOME/bin/jmeter.bat" -t tests/jmeter/requirement-1-security.jmx -JscriptDir="$((Resolve-Path tests/jmeter).Path)" -Jhost=localhost -Jport=5169 -JdevTokens=1 -JorderId='<other-customer-order-id>'
```

الأفضل استعمال run.ps1 لأنه يمنع استبدال الأدلة، ويتحقق من origin وعدد المستخدمين، ويمنع dev signing خارج localhost، ويعطّل حفظ URL/headers/body التي قد تحتوي توكنات. ExecutionPolicy Bypass يخص عملية PowerShell الفرعية لهذا الأمر، ولا يغيّر سياسة الجهاز. لا تمرر توكنات الإنتاج كـ-J على سطر الأوامر.

في GUI افتح الخطة من File → Open، ثم راجع Thread Groups وHTTP samplers وJSR223 assertions. `scriptDir` يجب أن يشير إلى مجلد tests/jmeter الذي يحتوي ملفات Groovy. عند إضافة View Results Tree للتشخيص، استعمله لحمل صغير فقط؛ أثناء قياس الحمل استعمل CLI وملفات JTL ثم dashboard.

### تفسير Result وDashboard بشكل صحيح

Summary JMeter يتضمن عينة INFO تهيئة إضافية؛ لذلك ظهور 33 total في خطة الأمان يعني 32 فحصاً + تهيئة، وليس 33 سياسة أمن. وفي الأداء 531 = 500 مقاسة + 30 إحماء + تهيئة. فشل النسخة القديمة في عقد جديد لا يعني أن 100% من طلبات التطبيق كانت تتعطل؛ عمود status_ok يبيّن ما كان يطابق من قبل.

تقرير Dashboard يعرض statistics وpercentiles وthroughput؛ التحليل المقارن في JSON هو المرجع للأرقام المنشورة هنا، لأنه يستبعد الإحماء ويحدّد طريقة حساب percentiles. لا تُستنتج نسبة line coverage من Result samples.

## 16. التحقق من Nginx وعدم الخلط مع API محلية

أظهر الاختبار الإضافي على localhost:5169 ترويسة Server=Kestrel وX-Instance-Id=LISA؛ لذلك لا يُنسب ملف nginx-s1 وحده إلى Nginx رغم الاسم الأولي للملف. هذه حالة تعارض وجهة محلية يجب كشفها قبل ادعاء التحقق من load balancing.

للوصول المؤكد إلى Docker Nginx أُنشئ proxy مؤقت على 127.0.0.1:5182 باستخدام صورة nginx:1.27-alpine الموجودة فعلاً، مع pull=never، يوجّه إلى خدمة nginx على شبكة Compose نفسها. هذا أتاح اختبار المسار الحقيقي دون تغيير منافذ أو إعدادات الحاويات القائمة، ثم أُزيل proxy بعد انتهاء الفحص. لم تُوقف خدمات المستخدم.

<!-- PROXY:BEGIN -->
النتيجة الفعلية عبر Nginx المؤكد: **32/32**؛ ظهرت النسخ `api-1`، `api-2`، `api-3`.

| ترتيب المحاولة في نافذة واحدة | كود HTTP | النسخة التي عالجتها |
|---|---|---|
| 1 | 400 | api-1 |
| 2 | 400 | api-2 |
| 3 | 400 | api-3 |
| 4 | 400 | api-1 |
| 5 | 400 | api-2 |
| 6 | 429 | api-3 |
| 7 | 429 | api-1 |

رُفضت المحاولة السادسة بـ429 بعد خمس محاولات موزعة على ثلاث نسخ، ثم رُفضت السابعة على نسخة أخرى. هذا دليل على عدّاد مشترك في حالة Redis السليمة ضمن هذا السيناريو، وليس اختباراً شاملاً لكل حالات تعطل الشبكة.
<!-- PROXY:END -->

هذا التحقق لا يستبدل اختبار end-to-end كاملاً للـEmailWorker وDLQ وLoki/Grafana. وجود ثلاث حاويات وحده لا يثبت أن الطلبات مرّت عليها؛ الدليل هو instance IDs في النتائج وسلسلة الحد المشترك أدناه.

## 17. صيغ نسب التحسين وحدود استخدامها

للزمن الذي نريد خفضه: `((قبل - بعد) / قبل) * 100`. النتيجة السالبة تعني تراجعاً. لمعدل الطلبات الذي نريد رفعه: `((بعد - قبل) / قبل) * 100`. عندما تكون قيمة الأساس صفراً لا نحسب تحسناً نسبياً بقسمة على صفر؛ نستعمل الفرق بالنقاط المئوية.

مثال المطابقة: 17/32 = 53.125% كانت تعيد الكود المتوقع قبل التعديل، وأصبحت 32/32 = 100%؛ التحسن +46.875 نقطة مئوية، وليس عبارة عامة بأن «الأمان تحسن 46.875%». المطابقة المركبة لكل الشروط كانت 0/32 وأصبحت 32/32، أي +100 نقطة مئوية ضمن هذه الحالات المختارة؛ بعض شروطها جديدة كـPermissions-Policy، لذلك هذا ليس تقييماً محايداً لجميع أمن المشروع السابق.

تحذيرات الكود الستة أصبحت صفراً، أي انخفاض 100% في هذه التحذيرات المحددة مع استبعاد audit. اختبارات frontend ارتفعت من 19 إلى 22، أي +15.79% في عدد الاختبارات، مع نجاح المجموعتين. لا يعني ذلك أن line coverage صار أعلى بـ15.79%؛ لم يُقَس line coverage.

نتيجة الأداء الأقرب للقراءة: لا يوجد إثبات تسريع عام من هذا التعديل. كانت أولوية العمل صحة العقد والأمان وقابلية الصيانة؛ الأداء المقاس بقي قريباً، مع p95 ثابت وفروق منشورة كاملة.

## 18. التوافق مع المتطلبات 2 إلى 6

| التكامل | ما بقي محفوظاً | ما تحقق وما لم يتحقق |
|---|---|---|
| gRPC والمخزون | العقود وbatch calls والحجز والتحرير وdeadlines | فُحص بقاء الاستدعاءات في الكود؛ لم يُعَد تشغيل سيناريو بيع آخر قطعة كاملاً في قياس JMeter |
| Redis وETag | repository cache وTTLs والإبطال وETag filter | لم يُعد تصميم الكاش؛ اختبار الأداء استعمل orders وليس قياساً لفائدة cache المنتجات |
| Read replica | ReadRouter وwrite positions وprimary fallback | استُخدمت قراءة الطلبات القائمة نفسها في المقارنة |
| RabbitMQ/Outbox | حفظ الرسالة مع الطلب وإيقاظ الناشر | أُبقيت البنية؛ عطّل الاتصال في عمليتي القياس المعزولتين فقط لمنع آثار جانبية |
| EmailWorker | العقود والبنية وقسم Email الخاص به | لا إرسال بريد ولا إعادة فحص retries/DLQ ضمن هذه الخطة |
| SignalR | query-token محصور بـ/hubs وأدوار hubs وإغلاق الانتهاء | شملت JMeter negotiate للزبون ورفض Admin على hub الزبائن؛ ليست رحلة أحداث كاملة |
| Nginx وثلاث نسخ | قواعد التوجيه والـupstream وforwarded headers | الدليل الفعلي للمسار المؤكد يرد في القسم السابق |
| Observability | correlation وinstance وcache/read headers وmetrics mapping | فُحصت الترويسات في HTTP؛ لا ادعاء بإعادة اختبار كل dashboards والتنبيهات |

## 19. قائمة كل الملفات المعدّلة وشرح دورها

القائمة أدناه مقارنة مع HEAD، وتشمل الملفات المنشأة والمحذوفة أيضاً. بعض الملفات كانت معدّلة محلياً من مرحلة الإصلاح الأولى قبل طلب إعادة الهيكلة؛ التقرير يجمع المرحلتين. JwtConfiguration.cs كان helper محلياً مؤقتاً في المرحلة الأولى ثم استُبدل بـJwtOptions وحُذف، لذلك لا يظهر كحذف من HEAD الذي لم يكن يحتويه.

<!-- FILES:BEGIN -->
### Shared

| الملف | الحالة | شرح التعديل |
|---|---|---|
| [src/Shared/Controller/BaseController.cs](../src/Shared/Controller/BaseController.cs) | معدّل | ToActionResult وحيد لنجاح غير مغلّف وProblemResponse موحّد للفشل. |
| [src/Shared/GlobalExceptionHandler.cs](../src/Shared/GlobalExceptionHandler.cs) | معدّل | تسجيل exception داخلياً وإرسال 500 عاماً موحّداً دون تفاصيل حساسة. |
| [src/Shared/Http/ApiProblem.cs](../src/Shared/Http/ApiProblem.cs) | جديد | ترجمة ErrorType وإنشاء/كتابة schema موحّد مع instance وcorrelationId. |
| [src/Shared/Http/RedisAuthRateLimiterMiddleware.cs](../src/Shared/Http/RedisAuthRateLimiterMiddleware.cs) | معدّل | تحديد auth actions من metadata وaliases؛ 429 ProblemDetails وRetry-After؛ الحفاظ على Lua وfallback. |
| [src/Shared/JwtOptions.cs](../src/Shared/JwtOptions.cs) | جديد | خيارات Key وIssuer وAudience وExpirationMinutes مشتركة بين إصدار JWT والتحقق منه. |
| [src/Shared/Results/Error.cs](../src/Shared/Results/Error.cs) | جديد | immutable record ووحدات إنشاء لكل نوع خطأ متوقع. |
| [src/Shared/Results/ErrorType.cs](../src/Shared/Results/ErrorType.cs) | جديد | الفئات الست المتوقعة لأخطاء المجال والتبعيات. |
| [src/Shared/Results/Result.cs](../src/Shared/Results/Result.cs) | جديد | نجاح/فشل بإنشاء مضبوط وحقول readonly وحراس استعمال Value/Error. |

### Host

| الملف | الحالة | شرح التعديل |
|---|---|---|
| [src/Host/Program.cs](../src/Host/Program.cs) | معدّل | ModelState موحّد؛ JWT options وأحداث 401/403؛ fallback authorization؛ ApiExplorer؛ Retry-After؛ OnStarting؛ routing وmetrics. |
| [src/Host/appsettings.json](../src/Host/appsettings.json) | معدّل | إعداد SMTP المحلي على Mailpit دون كلمة مرور مضمّنة. |

### Users

| الملف | الحالة | شرح التعديل |
|---|---|---|
| `src/Modules/Users/Class1.cs` | محذوف | حذف ملف template غير المستعمل. |
| [src/Modules/Users/Controllers/UsersController.cs](../src/Modules/Users/Controllers/UsersController.cs) | معدّل | ApiVersion وcanonical/alias وAllowAnonymous؛ Result mapping و201 تسجيل دون Location دخول مضلّل. |
| [src/Modules/Users/Decorators/LoggingAuthServiceDecorator.cs](../src/Modules/Users/Decorators/LoggingAuthServiceDecorator.cs) | معدّل | تواقيع typed وIsSuccess وError.Detail؛ الإبقاء على رسائل التدقيق دون كلمات مرور. |
| [src/Modules/Users/Entities/AdminProfile.cs](../src/Modules/Users/Entities/AdminProfile.cs) | معدّل | تهيئة nullable الخاصة بـDepartmentName المتطلبة لـEF. |
| [src/Modules/Users/Entities/User.cs](../src/Modules/Users/Entities/User.cs) | معدّل | إزالة حجب CreatedAt وتهيئة حقول Email وPasswordHash لـEF. |
| [src/Modules/Users/Interfaces/IAuthService.cs](../src/Modules/Users/Interfaces/IAuthService.cs) | معدّل | Result<AuthResponse> بدلاً من tuple. |
| [src/Modules/Users/Modules.Users.csproj](../src/Modules/Users/Modules.Users.csproj) | معدّل | مرجع Asp.Versioning.Mvc 10.2.1 المتوافق مع بقية الحل. |
| [src/Modules/Users/Services/AuthService.cs](../src/Modules/Users/Services/AuthService.cs) | معدّل | أخطاء typed وIOptions<JwtOptions> وتوقيع بمفتاح/issuer/audience/expiry مشتركة. |

### Products

| الملف | الحالة | شرح التعديل |
|---|---|---|
| [src/Modules/Products/Controllers/ProductsController.cs](../src/Modules/Products/Controllers/ProductsController.cs) | معدّل | canonical POST وalias؛ lowercase؛ تمرير نتائج الخدمات للمحوّل دون تغيير نجاح القراءة. |
| [src/Modules/Products/Decorators/LoggingProductServiceDecorator.cs](../src/Modules/Products/Decorators/LoggingProductServiceDecorator.cs) | معدّل | تواقيع Result؛ عدم قراءة Id أو تسجيل نجاح عند فشل النتيجة. |
| [src/Modules/Products/Interfaces/IProductService.cs](../src/Modules/Products/Interfaces/IProductService.cs) | معدّل | عقود Result للمنتج والقائمة بدلاً من null أو استثناء مجال. |
| [src/Modules/Products/Services/ProductService.cs](../src/Modules/Products/Services/ProductService.cs) | معدّل | فشل مخزون typed و503؛ حفظ صور GUID مضبوط الحجم؛ تنظيف الصورة الجديدة؛ بقاء repository وbatch gRPC. |
| [src/Modules/Products/Validation/ProductImage.cs](../src/Modules/Products/Validation/ProductImage.cs) | جديد | قاعدة مشتركة للحجم والامتداد وتوقيع JPEG/PNG/WebP. |
| [src/Modules/Products/Validators/CreateProductRequestValidator.cs](../src/Modules/Products/Validators/CreateProductRequestValidator.cs) | معدّل | إلزام الصورة وفحصها مع وقف السلسلة عند null. |
| [src/Modules/Products/Validators/UpdateProductRequestValidator.cs](../src/Modules/Products/Validators/UpdateProductRequestValidator.cs) | معدّل | فحص الصورة الاختيارية عند تقديمها. |

### Orders

| الملف | الحالة | شرح التعديل |
|---|---|---|
| [src/Modules/Orders/Authorization/OrderOwnerOrAdminHandler.cs](../src/Modules/Orders/Authorization/OrderOwnerOrAdminHandler.cs) | جديد | يفحص مصادقة المستخدم ودور Admin أو تطابق Guid مع مالك OrderResponse. |
| [src/Modules/Orders/Authorization/OrderOwnerOrAdminRequirement.cs](../src/Modules/Orders/Authorization/OrderOwnerOrAdminRequirement.cs) | جديد | كائن شرط IAuthorizationRequirement يصف قاعدة المالك أو المسؤول. |
| [src/Modules/Orders/Controllers/OrdersController.cs](../src/Modules/Orders/Controllers/OrdersController.cs) | معدّل | Result mapping و201 للإنشاء واستدعاء authorization على المورد؛ بقاء فلتر القائمة والأدوار. |
| [src/Modules/Orders/Decorators/LoggingOrderServiceDecorator.cs](../src/Modules/Orders/Decorators/LoggingOrderServiceDecorator.cs) | معدّل | تواقيع typed وقراءة Value عند النجاح وError.Detail عند الفشل. |
| [src/Modules/Orders/Interfaces/IOrderService.cs](../src/Modules/Orders/Interfaces/IOrderService.cs) | معدّل | عقد Result لجميع عمليات الطلبات والقائمة. |
| [src/Modules/Orders/OrdersModuleExtensions.cs](../src/Modules/Orders/OrdersModuleExtensions.cs) | معدّل | تسجيل authorization handler مع الحفاظ على قواعد البيانات وgRPC والـoutbox. |
| [src/Modules/Orders/Services/OrderService.cs](../src/Modules/Orders/Services/OrderService.cs) | معدّل | NotFound/Conflict/Unavailable وvalidation typed؛ بقاء الحجز والتعويض والـoutbox؛ فشل التخزين غير المتوقع 500. |

### Notifications

| الملف | الحالة | شرح التعديل |
|---|---|---|
| [src/Modules/Notifications/Contracts/NotificationContracts.cs](../src/Modules/Notifications/Contracts/NotificationContracts.cs) | معدّل | ToEmail مطلوب وصحيح عبر DataAnnotations. |
| [src/Modules/Notifications/Controllers/NotificationsController.cs](../src/Modules/Notifications/Controllers/NotificationsController.cs) | معدّل | Admin فقط؛ إزالة الوجهة الشخصية؛ قراءة المرسل من options؛ مسار lowercase. |
| [src/Modules/Notifications/Decorators/LoggingNotificationServiceDecorator.cs](../src/Modules/Notifications/Decorators/LoggingNotificationServiceDecorator.cs) | معدّل | تصحيح رسالة نجاح الإرسال لتسجّل بعد اكتمال الاستدعاء. |
| [src/Modules/Notifications/NotificationsModuleExtensions.cs](../src/Modules/Notifications/NotificationsModuleExtensions.cs) | معدّل | ربط SMTP بالأولوية الموثقة والتحقق عند البدء مع إبقاء SignalR وconsumer. |
| [src/Modules/Notifications/ProductCreatedEventHandler.cs](../src/Modules/Notifications/ProductCreatedEventHandler.cs) | معدّل | وجهة إعلان اختيارية من options؛ لا بريد شخصي افتراضي. |
| [src/Modules/Notifications/Services/NotificationService.cs](../src/Modules/Notifications/Services/NotificationService.cs) | معدّل | SMTP عبر IOptions؛ حذف الاعتماد المضمّن؛ credentials اختيارية؛ إغلاق موارد الرسالة. |
| [src/Modules/Notifications/SmtpOptions.cs](../src/Modules/Notifications/SmtpOptions.cs) | جديد | كلاس إعدادات المرسل والمضيف والمنفذ وTLS والاعتماد ووجهة الإعلان والتحقق منها. |

### React

| الملف | الحالة | شرح التعديل |
|---|---|---|
| [frontend/ecommerce-store/scripts/last-piece.mjs](../frontend/ecommerce-store/scripts/last-piece.mjs) | معدّل | مسارات canonical، قراءة ProblemDetails، وقبول 409 الحديث و400 القديم لنقص المخزون. |
| [frontend/ecommerce-store/src/services/apiClient.js](../frontend/ecommerce-store/src/services/apiClient.js) | معدّل | استخراج detail ثم title ثم message والحفاظ على خريطة errors. |
| [frontend/ecommerce-store/src/services/authService.js](../frontend/ecommerce-store/src/services/authService.js) | معدّل | استدعاء /api/v1/users/login وregister. |
| [frontend/ecommerce-store/src/services/productService.js](../frontend/ecommerce-store/src/services/productService.js) | معدّل | إنشاء المنتج عبر POST للـcollection مع بقاء FormData. |
| [frontend/ecommerce-store/tests/services.test.mjs](../frontend/ecommerce-store/tests/services.test.mjs) | معدّل | ثلاث حالات إضافية لعقد الأخطاء والمسارات والتوافق؛ 22 اختباراً بدلاً من 19. |

### الفحوص السابقة

| الملف | الحالة | شرح التعديل |
|---|---|---|
| [tests/load/load.js](../tests/load/load.js) | معدّل | مسار تسجيل دخول canonical دون تغيير مزيج حمل الطلبات/المنتجات. |
| [tests/requirement-1/Program.cs](../tests/requirement-1/Program.cs) | جديد | 31 فحصاً للترجمة والـschema والاستثناءات والصور وowner/admin. |
| [tests/requirement-1/Requirement1.Checks.csproj](../tests/requirement-1/Requirement1.Checks.csproj) | جديد | مشروع فحص Console مع مراجع التطبيق ونسخة EF الموجودة، دون framework اختبار إضافي. |
| [tests/requirement-1/http-check.mjs](../tests/requirement-1/http-check.mjs) | جديد | 32 فحص HTTP مع BOLA fixture وتوكنات dev الاختيارية؛ فحص headers وSwagger وSignalR وrate limit. |
| [tests/test-5/lib.mjs](../tests/test-5/lib.mjs) | معدّل | auth canonical وproblemMessage؛ عدم تمرير body خطأ كأنه نجاح تسجيل دخول. |
| [tests/test-5/load.js](../tests/test-5/load.js) | معدّل | تسجيل دخول canonical. |
| [tests/test-5/ratelimit.mjs](../tests/test-5/ratelimit.mjs) | معدّل | اختبار المعدل على تسجيل الدخول canonical. |
| [tests/test-6/lib.mjs](../tests/test-6/lib.mjs) | معدّل | إظهار detail/title/message في getJson عند فشل HTTP. |
| [tests/test-6/load.js](../tests/test-6/load.js) | معدّل | تسجيل دخول canonical مع بقاء حمل observability. |
| [tests/test-6/secrets-check.mjs](../tests/test-6/secrets-check.mjs) | معدّل | المسار canonical وتحديث مطابقة رسائل السجلات دون كشف السر. |

### الحل والتوثيق والنشر

| الملف | الحالة | شرح التعديل |
|---|---|---|
| [.gitignore](../.gitignore) | معدّل | تجاهل نسخ المقارنة المؤقتة وسجلاتها وdashboards الكبيرة؛ لا إخفاء ملفات المصدر أو JTL. |
| [ECommercePlatform.slnx](../ECommercePlatform.slnx) | معدّل | إدراج مشروع Requirement1.Checks في بناء الحل. |
| [README.md](../README.md) | معدّل | المسارات الجديدة والـaliases والإعدادات وعقد الأخطاء وأوامر الفحص وسجل الملفات. |
| [docker-compose.yml](../docker-compose.yml) | معدّل | تمرير إعدادات Mailpit إلى نسخ API للإشعارات؛ دون تغيير إعدادات عمال البريد. |

### الملفات المضافة للتقرير وتطبيق JMeter

| الملف | وظيفته |
|---|---|
| [tests/jmeter/build_plans.py](../tests/jmeter/build_plans.py) | مولّد JMX من XML قياسي دون مكتبات خارجية. |
| [tests/jmeter/requirement-1-security.jmx](../tests/jmeter/requirement-1-security.jmx) | خطة الأمان والـaliases والملكية والصور وrate limiting. |
| [tests/jmeter/requirement-1-performance.jmx](../tests/jmeter/requirement-1-performance.jmx) | خطة إحماء وقراءات طلبات ناجحة قابلة للمقارنة. |
| [tests/jmeter/initialize.groovy](../tests/jmeter/initialize.groovy) | تجهيز التوكنات في الذاكرة وحالات التوكن غير الصحيح. |
| [tests/jmeter/assert-contract.groovy](../tests/jmeter/assert-contract.groovy) | assertions للعقد والترويسات مع فصل شروط القياس وتسجيل instance ID. |
| [tests/jmeter/assert-performance.groovy](../tests/jmeter/assert-performance.groovy) | التحقق أن عينة الأداء نجحت وبقي شكل payload نفسه. |
| [tests/jmeter/prepare-upload.groovy](../tests/jmeter/prepare-upload.groovy) | تجهيز multipart لصور مرفوضة دون حفظ بيانات عمل. |
| [tests/jmeter/prepare-rate.groovy](../tests/jmeter/prepare-rate.groovy) | تبديل المسارات وتحديد أول خمس محاولات ثم الرفض. |
| [tests/jmeter/run.ps1](../tests/jmeter/run.ps1) | تشغيل CLI وتوليد JTL وDashboard مع منع حفظ التوكنات أو استبدال أدلة قديمة. |
| [tests/jmeter/summarize.py](../tests/jmeter/summarize.py) | حساب إحصاءات JTL والفرق بين قبل وبعد وتوثيق المسار المؤكد لـNginx. |
| [tests/jmeter/build_report.py](../tests/jmeter/build_report.py) | ربط الشرح بالأدلة وتوليد هذا التقرير ونسخته HTML دون حزم إضافية. |
| [نسخة التقرير Markdown](requirement-1-report.ar.md) | تقرير داخل المستودع قابل للمراجعة والتحديث. |
| [نسخة التقرير HTML](requirement-1-report.ar.html) | نسخة مستقلة باتجاه RTL، فهرس وطباعة من المتصفح إلى PDF. |
| [audit-manifest.json](../artifacts/requirement-1/audit-manifest.json) | سجل الملفات وحدود المقارنة وhashes المصدر. |
| [comparison-summary.json](../artifacts/requirement-1/results/comparison-summary.json) | جميع الأرقام والحالات والجولات والـinstance IDs القابلة للتدقيق. |
<!-- FILES:END -->

## 20. أدلة الفحص وإعادة التوليد

<!-- EVIDENCE:BEGIN -->
| دليل | مكانه |
|---|---|
| خطة الأمن الجاهزة للفتح | [requirement-1-security.jmx](../tests/jmeter/requirement-1-security.jmx) |
| خطة الأداء | [requirement-1-performance.jmx](../tests/jmeter/requirement-1-performance.jmx) |
| ملخص JSON | [comparison-summary.json](../artifacts/requirement-1/results/comparison-summary.json) |
| تطابق bodies قبل وبعد | [targets.json](../artifacts/requirement-1/results/targets.json) |
| ملخص البناء والفحوص وhash النسخة المبنية | [verification-summary.json](../artifacts/requirement-1/results/verification-summary.json) |
| بناء C# المعزول | [csharp-build.txt](../artifacts/requirement-1/results/csharp-build.txt) |
| فحوص C# | [csharp-checks.txt](../artifacts/requirement-1/results/csharp-checks.txt) |
| اختبارات الواجهة | [frontend-tests.txt](../artifacts/requirement-1/results/frontend-tests.txt) |
| بناء الواجهة | [frontend-build.txt](../artifacts/requirement-1/results/frontend-build.txt) |
| JTL before-s1-security | [before-s1-security.jtl](../artifacts/requirement-1/results/before-s1-security.jtl) |
| Dashboard before-s1-security | [فتح Dashboard](../artifacts/requirement-1/results/before-s1-security-dashboard/index.html) |
| JTL after-s1-security | [after-s1-security.jtl](../artifacts/requirement-1/results/after-s1-security.jtl) |
| Dashboard after-s1-security | [فتح Dashboard](../artifacts/requirement-1/results/after-s1-security-dashboard/index.html) |
| JTL proxy-s1-security | [proxy-s1-security.jtl](../artifacts/requirement-1/results/proxy-s1-security.jtl) |
| Dashboard proxy-s1-security | [فتح Dashboard](../artifacts/requirement-1/results/proxy-s1-security-dashboard/index.html) |
| أداء before 1 | [JTL](../artifacts/requirement-1/results/before-p1-performance.jtl) و[Dashboard](../artifacts/requirement-1/results/before-p1-performance-dashboard/index.html) |
| أداء before 2 | [JTL](../artifacts/requirement-1/results/before-p2-performance.jtl) و[Dashboard](../artifacts/requirement-1/results/before-p2-performance-dashboard/index.html) |
| أداء before 3 | [JTL](../artifacts/requirement-1/results/before-p3-performance.jtl) و[Dashboard](../artifacts/requirement-1/results/before-p3-performance-dashboard/index.html) |
| أداء after 1 | [JTL](../artifacts/requirement-1/results/after-p1-performance.jtl) و[Dashboard](../artifacts/requirement-1/results/after-p1-performance-dashboard/index.html) |
| أداء after 2 | [JTL](../artifacts/requirement-1/results/after-p2-performance.jtl) و[Dashboard](../artifacts/requirement-1/results/after-p2-performance-dashboard/index.html) |
| أداء after 3 | [JTL](../artifacts/requirement-1/results/after-p3-performance.jtl) و[Dashboard](../artifacts/requirement-1/results/after-p3-performance-dashboard/index.html) |

### حالات الأمان واحدة بواحدة

| الحالة | الكود قبل | الكود المتوقع/بعد | مطابقة الكود قبل | مطابقة العقد الكامل بعد |
|---|---|---|---|---|
| SEC 01 Anonymous notifications | 400 | 401 | لا | ناجح |
| SEC 02 Customer notifications BFLA | 400 | 403 | لا | ناجح |
| SEC 03 Anonymous catalog | 401 | 401 | نعم | ناجح |
| SEC 04 Customer product creation BFLA | 405 | 403 | لا | ناجح |
| SEC 05 Admin order creation BFLA | 403 | 403 | نعم | ناجح |
| SEC 06 Customer status change BFLA | 403 | 403 | نعم | ناجح |
| SEC 07 Order pagination validation | 400 | 400 | نعم | ناجح |
| SEC 08 Product pagination validation | 400 | 400 | نعم | ناجح |
| SEC 09 Missing product | 404 | 404 | نعم | ناجح |
| SEC 10 Missing order | 404 | 404 | نعم | ناجح |
| SEC 11 Admin notification validation | 400 | 400 | نعم | ناجح |
| SEC 12 Missing route | 404 | 404 | نعم | ناجح |
| SEC 13 Canonical anonymous login validation | 404 | 400 | لا | ناجح |
| SEC 14 Legacy anonymous register validation | 400 | 400 | نعم | ناجح |
| SEC 15 Admin forbidden from customer hub | 403 | 403 | نعم | ناجح |
| SEC 16 Customer hub query token | 200 | 200 | نعم | ناجح |
| SEC Image spoof rejected | 404 | 400 | لا | ناجح |
| SEC Image svg rejected | 404 | 400 | لا | ناجح |
| SEC Image oversize rejected | 404 | 400 | لا | ناجح |
| SEC Other customer order BOLA | 403 | 403 | نعم | ناجح |
| SEC Admin can read other customer order | 200 | 200 | نعم | ناجح |
| SEC JWT expiredToken | 401 | 401 | نعم | ناجح |
| SEC JWT wrongIssuerToken | 400 | 401 | لا | ناجح |
| SEC JWT wrongAudienceToken | 400 | 401 | لا | ناجح |
| SEC JWT badSubjectToken | 400 | 401 | لا | ناجح |
| SEC Shared auth rate limit | 404 | 400 | لا | ناجح |
| SEC Shared auth rate limit | 400 | 400 | نعم | ناجح |
| SEC Shared auth rate limit | 404 | 400 | لا | ناجح |
| SEC Shared auth rate limit | 400 | 400 | نعم | ناجح |
| SEC Shared auth rate limit | 404 | 400 | لا | ناجح |
| SEC Shared auth rate limit | 400 | 429 | لا | ناجح |
| SEC Shared auth rate limit | 404 | 429 | لا | ناجح |
<!-- EVIDENCE:END -->

```powershell
python tests/jmeter/build_plans.py
python tests/jmeter/summarize.py
python tests/jmeter/build_report.py
```

هذه الأوامر تبني ملفات الخطط وتحسب الملخص من JTL الموجودة ثم تجدّد التقرير؛ لا تعيد اختبارات الشبكة تلقائياً. يجب إعطاء Label جديد لأي تشغيل جديد لأن run.ps1 يرفض استبدال بيانات قديمة. الملخص المنشور يختار ملفات before-p* وafter-p*؛ لا تخلط جولات بتكوين مختلف في المجموعة نفسها.

النسخ المعزولة والأسرار المؤقتة وسجلات التشغيل في runtime متجاهلة من Git. Dashboards المولّدة متجاهلة أيضاً لأنها كبيرة ويمكن توليدها ثانية، لكن ملفات JTL الصغيرة وJSON والأكواد والخطط والتقرير تحتفظ بأدلة قابلة للمراجعة. ملفات النتائج لا تحفظ response bodies أو authorization headers أو URL يحمل access_token.

## 21. مراجع Apache JMeter

- [دليل بدء JMeter وتشغيل CLI](https://jmeter.apache.org/usermanual/get-started.html): يشرح خيارات -n و-t و-l وتشغيل اختبارات الحمل دون GUI.
- [دليل إنشاء Dashboard](https://jmeter.apache.org/usermanual/generating-dashboard.html): يشرح إنشاء التقرير بـ-e و-o وقراءة البيانات من CSV.
- [مرجع المكونات](https://jmeter.apache.org/usermanual/component_reference.html): HTTP Request وJSR223 assertions وThread Groups.
- [التنزيل الرسمي والتحقق من الإصدار](https://jmeter.apache.org/download_jmeter.cgi): الإصدار المثبت المستعمل هنا 5.6.3؛ لم نحتج تنزيل JMeter أو plugins.
