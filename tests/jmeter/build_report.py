"""Refresh the Arabic repository report and its standalone RTL HTML edition."""
import hashlib
import html
import json
import re
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
REPORT = REPO / 'docs/requirement-1-report.ar.md'
RESULTS = REPO / 'artifacts/requirement-1/results'
summary = json.loads((RESULTS / 'comparison-summary.json').read_text(encoding='utf-8'))
manifest_path = REPO / 'artifacts/requirement-1/audit-manifest.json'
manifest = json.loads(manifest_path.read_text(encoding='utf-8'))

DESCRIPTIONS = {
    '.gitignore': 'تجاهل نسخ المقارنة المؤقتة وسجلاتها وdashboards الكبيرة؛ لا إخفاء ملفات المصدر أو JTL.',
    'ECommercePlatform.slnx': 'إدراج مشروع Requirement1.Checks في بناء الحل.',
    'README.md': 'المسارات الجديدة والـaliases والإعدادات وعقد الأخطاء وأوامر الفحص وسجل الملفات.',
    'docker-compose.yml': 'تمرير إعدادات Mailpit إلى نسخ API للإشعارات؛ دون تغيير إعدادات عمال البريد.',
    'frontend/ecommerce-store/scripts/last-piece.mjs': 'مسارات canonical، قراءة ProblemDetails، وقبول 409 الحديث و400 القديم لنقص المخزون.',
    'frontend/ecommerce-store/src/services/apiClient.js': 'استخراج detail ثم title ثم message والحفاظ على خريطة errors.',
    'frontend/ecommerce-store/src/services/authService.js': 'استدعاء /api/v1/users/login وregister.',
    'frontend/ecommerce-store/src/services/productService.js': 'إنشاء المنتج عبر POST للـcollection مع بقاء FormData.',
    'frontend/ecommerce-store/tests/services.test.mjs': 'ثلاث حالات إضافية لعقد الأخطاء والمسارات والتوافق؛ 22 اختباراً بدلاً من 19.',
    'src/Host/Program.cs': 'ModelState موحّد؛ JWT options وأحداث 401/403؛ fallback authorization؛ ApiExplorer؛ Retry-After؛ OnStarting؛ routing وmetrics.',
    'src/Host/appsettings.json': 'إعداد SMTP المحلي على Mailpit دون كلمة مرور مضمّنة.',
    'src/Modules/Notifications/Contracts/NotificationContracts.cs': 'ToEmail مطلوب وصحيح عبر DataAnnotations.',
    'src/Modules/Notifications/Controllers/NotificationsController.cs': 'Admin فقط؛ إزالة الوجهة الشخصية؛ قراءة المرسل من options؛ مسار lowercase.',
    'src/Modules/Notifications/Decorators/LoggingNotificationServiceDecorator.cs': 'تصحيح رسالة نجاح الإرسال لتسجّل بعد اكتمال الاستدعاء.',
    'src/Modules/Notifications/NotificationsModuleExtensions.cs': 'ربط SMTP بالأولوية الموثقة والتحقق عند البدء مع إبقاء SignalR وconsumer.',
    'src/Modules/Notifications/ProductCreatedEventHandler.cs': 'وجهة إعلان اختيارية من options؛ لا بريد شخصي افتراضي.',
    'src/Modules/Notifications/Services/NotificationService.cs': 'SMTP عبر IOptions؛ حذف الاعتماد المضمّن؛ credentials اختيارية؛ إغلاق موارد الرسالة.',
    'src/Modules/Notifications/SmtpOptions.cs': 'كلاس إعدادات المرسل والمضيف والمنفذ وTLS والاعتماد ووجهة الإعلان والتحقق منها.',
    'src/Modules/Orders/Authorization/OrderOwnerOrAdminHandler.cs': 'يفحص مصادقة المستخدم ودور Admin أو تطابق Guid مع مالك OrderResponse.',
    'src/Modules/Orders/Authorization/OrderOwnerOrAdminRequirement.cs': 'كائن شرط IAuthorizationRequirement يصف قاعدة المالك أو المسؤول.',
    'src/Modules/Orders/Controllers/OrdersController.cs': 'Result mapping و201 للإنشاء واستدعاء authorization على المورد؛ بقاء فلتر القائمة والأدوار.',
    'src/Modules/Orders/Decorators/LoggingOrderServiceDecorator.cs': 'تواقيع typed وقراءة Value عند النجاح وError.Detail عند الفشل.',
    'src/Modules/Orders/Interfaces/IOrderService.cs': 'عقد Result لجميع عمليات الطلبات والقائمة.',
    'src/Modules/Orders/OrdersModuleExtensions.cs': 'تسجيل authorization handler مع الحفاظ على قواعد البيانات وgRPC والـoutbox.',
    'src/Modules/Orders/Services/OrderService.cs': 'NotFound/Conflict/Unavailable وvalidation typed؛ بقاء الحجز والتعويض والـoutbox؛ فشل التخزين غير المتوقع 500.',
    'src/Modules/Products/Controllers/ProductsController.cs': 'canonical POST وalias؛ lowercase؛ تمرير نتائج الخدمات للمحوّل دون تغيير نجاح القراءة.',
    'src/Modules/Products/Decorators/LoggingProductServiceDecorator.cs': 'تواقيع Result؛ عدم قراءة Id أو تسجيل نجاح عند فشل النتيجة.',
    'src/Modules/Products/Interfaces/IProductService.cs': 'عقود Result للمنتج والقائمة بدلاً من null أو استثناء مجال.',
    'src/Modules/Products/Services/ProductService.cs': 'فشل مخزون typed و503؛ حفظ صور GUID مضبوط الحجم؛ تنظيف الصورة الجديدة؛ بقاء repository وbatch gRPC.',
    'src/Modules/Products/Validation/ProductImage.cs': 'قاعدة مشتركة للحجم والامتداد وتوقيع JPEG/PNG/WebP.',
    'src/Modules/Products/Validators/CreateProductRequestValidator.cs': 'إلزام الصورة وفحصها مع وقف السلسلة عند null.',
    'src/Modules/Products/Validators/UpdateProductRequestValidator.cs': 'فحص الصورة الاختيارية عند تقديمها.',
    'src/Modules/Users/Class1.cs': 'حذف ملف template غير المستعمل.',
    'src/Modules/Users/Controllers/UsersController.cs': 'ApiVersion وcanonical/alias وAllowAnonymous؛ Result mapping و201 تسجيل دون Location دخول مضلّل.',
    'src/Modules/Users/Decorators/LoggingAuthServiceDecorator.cs': 'تواقيع typed وIsSuccess وError.Detail؛ الإبقاء على رسائل التدقيق دون كلمات مرور.',
    'src/Modules/Users/Entities/AdminProfile.cs': 'تهيئة nullable الخاصة بـDepartmentName المتطلبة لـEF.',
    'src/Modules/Users/Entities/User.cs': 'إزالة حجب CreatedAt وتهيئة حقول Email وPasswordHash لـEF.',
    'src/Modules/Users/Interfaces/IAuthService.cs': 'Result<AuthResponse> بدلاً من tuple.',
    'src/Modules/Users/Modules.Users.csproj': 'مرجع Asp.Versioning.Mvc 10.2.1 المتوافق مع بقية الحل.',
    'src/Modules/Users/Services/AuthService.cs': 'أخطاء typed وIOptions<JwtOptions> وتوقيع بمفتاح/issuer/audience/expiry مشتركة.',
    'src/Shared/Controller/BaseController.cs': 'ToActionResult وحيد لنجاح غير مغلّف وProblemResponse موحّد للفشل.',
    'src/Shared/GlobalExceptionHandler.cs': 'تسجيل exception داخلياً وإرسال 500 عاماً موحّداً دون تفاصيل حساسة.',
    'src/Shared/Http/ApiProblem.cs': 'ترجمة ErrorType وإنشاء/كتابة schema موحّد مع instance وcorrelationId.',
    'src/Shared/Http/RedisAuthRateLimiterMiddleware.cs': 'تحديد auth actions من metadata وaliases؛ 429 ProblemDetails وRetry-After؛ الحفاظ على Lua وfallback.',
    'src/Shared/JwtOptions.cs': 'خيارات Key وIssuer وAudience وExpirationMinutes مشتركة بين إصدار JWT والتحقق منه.',
    'src/Shared/Results/Error.cs': 'immutable record ووحدات إنشاء لكل نوع خطأ متوقع.',
    'src/Shared/Results/ErrorType.cs': 'الفئات الست المتوقعة لأخطاء المجال والتبعيات.',
    'src/Shared/Results/Result.cs': 'نجاح/فشل بإنشاء مضبوط وحقول readonly وحراس استعمال Value/Error.',
    'tests/load/load.js': 'مسار تسجيل دخول canonical دون تغيير مزيج حمل الطلبات/المنتجات.',
    'tests/requirement-1/Program.cs': '31 فحصاً للترجمة والـschema والاستثناءات والصور وowner/admin.',
    'tests/requirement-1/Requirement1.Checks.csproj': 'مشروع فحص Console مع مراجع التطبيق ونسخة EF الموجودة، دون framework اختبار إضافي.',
    'tests/requirement-1/http-check.mjs': '32 فحص HTTP مع BOLA fixture وتوكنات dev الاختيارية؛ فحص headers وSwagger وSignalR وrate limit.',
    'tests/test-5/lib.mjs': 'auth canonical وproblemMessage؛ عدم تمرير body خطأ كأنه نجاح تسجيل دخول.',
    'tests/test-5/load.js': 'تسجيل دخول canonical.',
    'tests/test-5/ratelimit.mjs': 'اختبار المعدل على تسجيل الدخول canonical.',
    'tests/test-6/lib.mjs': 'إظهار detail/title/message في getJson عند فشل HTTP.',
    'tests/test-6/load.js': 'تسجيل دخول canonical مع بقاء حمل observability.',
    'tests/test-6/secrets-check.mjs': 'المسار canonical وتحديث مطابقة رسائل السجلات دون كشف السر.',
}
missing = [item['path'] for item in manifest['files'] if item['path'] not in DESCRIPTIONS]
if missing:
    raise SystemExit(f'Missing file explanations: {missing}')


def block(text, name, replacement):
    pattern = rf'(<!-- {re.escape(name)}:BEGIN -->).*?(<!-- {re.escape(name)}:END -->)'
    updated, count = re.subn(pattern, lambda match: match[1] + '\n' + replacement.strip() + '\n' + match[2], text, flags=re.S)
    if count != 1:
        raise ValueError(f'Expected exactly one {name} block, found {count}')
    return updated


text = REPORT.read_text(encoding='utf-8')
security = summary['security']
before = summary['performance']['before']['median']
after = summary['performance']['after']['median']
improvement = summary['performance']['improvement_percent']
lines = ['| مقياس فعلي | قبل | بعد | تفسير النتيجة |', '|---|---|---|---|',
    '| مطابقة الحالة كاملة، status وschema والترويسات | 0/32 | 32/32 | +100 نقطة مئوية ضمن العقد المختبر فقط |',
    '| كود HTTP المتوقع وحده | 17/32، أي 53.125% | 32/32، أي 100% | +46.875 نقطة مئوية؛ يشمل توجيه المسارات أيضاً |',
    '| ProblemDetails المستوفي لكل الحقول والترويسات الخاصة به | 0/30 | 30/30 | ليس معناه أن النسخة القديمة لم تستعمل ProblemDetails في أي موضع |',
    '| مجموعة الترويسات المطلوبة كاملة | 0/32 | 32/32 | الترويسات الجديدة تدخل في هذا الفحص |',
    '| فحوص C# الحالية | مشروع الفحص لم يكن موجوداً | 31/31 | لا تُحسب نسبة زيادة من أساس صفر |',
    '| اختبارات frontend | 19/19 | 22/22 | +3 حالات، أي +15.79% في العدد |',
    '| تحذيرات compilation المحددة | 6 | 0 | انخفاض 100%؛ NuGet audit مستبعد من هذا العدد |',
    '| أخطاء قراءات الأداء | 0/1500 | 0/1500 | جميع العينات المقاسة ناجحة |']
metrics = [('mean_ms', 'وسيط متوسط زمن الجولة، ms'), ('p50_ms', 'وسيط p50 للجولات، ms'),
           ('p95_ms', 'وسيط p95 للجولات، ms'), ('p99_ms', 'وسيط p99 للجولات، ms'),
           ('throughput_per_second', 'وسيط throughput، طلب/ثانية')]
for key, label in metrics:
    value = improvement[key]
    interpretation = 'دون تغير مقاس' if value == 0 else (f'تحسن مقاس {value:.2f}%' if value > 0 else f'تراجع مقاس {abs(value):.2f}%')
    lines.append(f'| {label} | {before[key]:.3f} | {after[key]:.3f} | {interpretation} |')
lines += ['', 'الأرقام الصغيرة والفروق بين percentiles متأثرة بعينة قصيرة ودقة التسجيل بالميلي ثانية. ارتفاع p50 من 7 إلى 8ms لا يبرر تعميم تراجع 14.29% على النظام كله، كما أن تحسّن p99 من 13 إلى 11ms لا يبرر تعميم تسريع 15.38% عليه. لا يوجد دليل كافٍ هنا على تسريع عام.']
lines += ['', '### الجولات الأصلية', '', '| الجولة | العينات | متوسط ms | p50 ms | p95 ms | p99 ms | طلب/ثانية | فشل |', '|---|---|---|---|---|---|---|---|']
for label, arabic in [('before', 'قبل'), ('after', 'بعد')]:
    for index, run in enumerate(summary['performance'][label]['runs'], 1):
        lines.append(f"| {arabic} {index} | {run['samples']} | {run['mean_ms']:.3f} | {run['p50_ms']} | {run['p95_ms']} | {run['p99_ms']} | {run['throughput_per_second']:.3f} | {run['failures']} |")
text = block(text, 'RESULTS', '\n'.join(lines))
code = (REPO / 'src/Shared/Results/Result.cs').read_text(encoding='utf-8-sig').strip()
text = block(text, 'RESULT-CODE', '```csharp\n' + code + '\n```')

groups = [('Shared', 'src/Shared/'), ('Host', 'src/Host/'), ('Users', 'src/Modules/Users/'),
          ('Products', 'src/Modules/Products/'), ('Orders', 'src/Modules/Orders/'),
          ('Notifications', 'src/Modules/Notifications/'), ('React', 'frontend/ecommerce-store/'),
          ('الفحوص السابقة', 'tests/'), ('الحل والتوثيق والنشر', '')]
remaining = list(manifest['files'])
lines = []
for name, prefix in groups:
    files = [item for item in remaining if item['path'].startswith(prefix)]
    if not files:
        continue
    lines += [f'### {name}', '', '| الملف | الحالة | شرح التعديل |', '|---|---|---|']
    for item in files:
        path = item['path']
        status = {'created': 'جديد', 'modified': 'معدّل', 'deleted': 'محذوف'}[item['status']]
        link = f'[{path}](../{path})' if item['status'] != 'deleted' else f'`{path}`'
        lines.append(f'| {link} | {status} | {DESCRIPTIONS[path]} |')
        if (REPO / path).is_file():
            item['sha256_after'] = hashlib.sha256((REPO / path).read_bytes()).hexdigest()
    lines.append('')
    remaining = [item for item in remaining if item not in files]
lines += ['### الملفات المضافة للتقرير وتطبيق JMeter', '', '| الملف | وظيفته |', '|---|---|']
jmeter_descriptions = {
    'build_plans.py': 'مولّد JMX من XML قياسي دون مكتبات خارجية.',
    'requirement-1-security.jmx': 'خطة الأمان والـaliases والملكية والصور وrate limiting.',
    'requirement-1-performance.jmx': 'خطة إحماء وقراءات طلبات ناجحة قابلة للمقارنة.',
    'initialize.groovy': 'تجهيز التوكنات في الذاكرة وحالات التوكن غير الصحيح.',
    'assert-contract.groovy': 'assertions للعقد والترويسات مع فصل شروط القياس وتسجيل instance ID.',
    'assert-performance.groovy': 'التحقق أن عينة الأداء نجحت وبقي شكل payload نفسه.',
    'prepare-upload.groovy': 'تجهيز multipart لصور مرفوضة دون حفظ بيانات عمل.',
    'prepare-rate.groovy': 'تبديل المسارات وتحديد أول خمس محاولات ثم الرفض.',
    'run.ps1': 'تشغيل CLI وتوليد JTL وDashboard مع منع حفظ التوكنات أو استبدال أدلة قديمة.',
    'summarize.py': 'حساب إحصاءات JTL والفرق بين قبل وبعد وتوثيق المسار المؤكد لـNginx.',
    'build_report.py': 'ربط الشرح بالأدلة وتوليد هذا التقرير ونسخته HTML دون حزم إضافية.',
}
for name, description in jmeter_descriptions.items():
    path = f'tests/jmeter/{name}'
    lines.append(f'| [{path}](../{path}) | {description} |')
lines += ['| [نسخة التقرير Markdown](requirement-1-report.ar.md) | تقرير داخل المستودع قابل للمراجعة والتحديث. |',
          '| [نسخة التقرير HTML](requirement-1-report.ar.html) | نسخة مستقلة باتجاه RTL، فهرس وطباعة من المتصفح إلى PDF. |',
          '| [audit-manifest.json](../artifacts/requirement-1/audit-manifest.json) | سجل الملفات وحدود المقارنة وhashes المصدر. |',
          '| [comparison-summary.json](../artifacts/requirement-1/results/comparison-summary.json) | جميع الأرقام والحالات والجولات والـinstance IDs القابلة للتدقيق. |']
text = block(text, 'FILES', '\n'.join(lines))

proxy = summary.get('nginx')
if proxy:
    lines = [f"النتيجة الفعلية عبر Nginx المؤكد: **{proxy['passed']}/{proxy['samples']}**؛ ظهرت النسخ " + '، '.join(f'`{instance}`' for instance in proxy['instance_ids']) + '.',
             '', '| ترتيب المحاولة في نافذة واحدة | كود HTTP | النسخة التي عالجتها |', '|---|---|---|']
    for index, sample in enumerate(proxy['rate_limit_sequence'], 1):
        lines.append(f"| {index} | {sample['responseCode']} | {sample['instance_id']} |")
    lines += ['', 'رُفضت المحاولة السادسة بـ429 بعد خمس محاولات موزعة على ثلاث نسخ، ثم رُفضت السابعة على نسخة أخرى. هذا دليل على عدّاد مشترك في حالة Redis السليمة ضمن هذا السيناريو، وليس اختباراً شاملاً لكل حالات تعطل الشبكة.']
    text = block(text, 'PROXY', '\n'.join(lines))

lines = ['| دليل | مكانه |', '|---|---|',
    '| خطة الأمن الجاهزة للفتح | [requirement-1-security.jmx](../tests/jmeter/requirement-1-security.jmx) |',
    '| خطة الأداء | [requirement-1-performance.jmx](../tests/jmeter/requirement-1-performance.jmx) |',
    '| ملخص JSON | [comparison-summary.json](../artifacts/requirement-1/results/comparison-summary.json) |',
    '| تطابق bodies قبل وبعد | [targets.json](../artifacts/requirement-1/results/targets.json) |',
    '| ملخص البناء والفحوص وhash النسخة المبنية | [verification-summary.json](../artifacts/requirement-1/results/verification-summary.json) |',
    '| بناء C# المعزول | [csharp-build.txt](../artifacts/requirement-1/results/csharp-build.txt) |',
    '| فحوص C# | [csharp-checks.txt](../artifacts/requirement-1/results/csharp-checks.txt) |',
    '| اختبارات الواجهة | [frontend-tests.txt](../artifacts/requirement-1/results/frontend-tests.txt) |',
    '| بناء الواجهة | [frontend-build.txt](../artifacts/requirement-1/results/frontend-build.txt) |']
for name in ['before-s1-security', 'after-s1-security', 'proxy-s1-security']:
    lines.append(f'| JTL {name} | [{name}.jtl](../artifacts/requirement-1/results/{name}.jtl) |')
    lines.append(f'| Dashboard {name} | [فتح Dashboard](../artifacts/requirement-1/results/{name}-dashboard/index.html) |')
for label in ['before', 'after']:
    for index in range(1, 4):
        name = f'{label}-p{index}-performance'
        lines.append(f'| أداء {label} {index} | [JTL](../artifacts/requirement-1/results/{name}.jtl) و[Dashboard](../artifacts/requirement-1/results/{name}-dashboard/index.html) |')
lines += ['', '### حالات الأمان واحدة بواحدة', '', '| الحالة | الكود قبل | الكود المتوقع/بعد | مطابقة الكود قبل | مطابقة العقد الكامل بعد |', '|---|---|---|---|---|']
for old, new in zip(security['before']['cases'], security['after']['cases'], strict=True):
    if old['label'] != new['label']:
        raise ValueError('Security runs do not have matching case sequences')
    lines.append(f"| {old['label']} | {old['responseCode']} | {new['responseCode']} | {'نعم' if old['status_ok'] == 'true' else 'لا'} | {'ناجح' if new['success'] == 'true' else 'فشل'} |")
text = block(text, 'EVIDENCE', '\n'.join(lines))
REPORT.write_text(text, encoding='utf-8')
manifest['report_created_files'] = [f'tests/jmeter/{name}' for name in jmeter_descriptions] + ['docs/requirement-1-report.ar.md', 'docs/requirement-1-report.ar.html']
manifest['measurements'] = 'artifacts/requirement-1/results/comparison-summary.json'
manifest_path.write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + '\n', encoding='utf-8')


def inline(value):
    tokens = []
    def protect(markup):
        tokens.append(markup)
        return f'\x00{len(tokens) - 1}\x00'
    value = re.sub(r'`([^`]+)`', lambda match: protect('<code dir="ltr">' + html.escape(match[1]) + '</code>'), value)
    value = re.sub(r'\[([^\]]+)\]\(([^)]+)\)', lambda match: protect('<a href="' + html.escape(match[2], quote=True) + '">' + html.escape(match[1]) + '</a>'), value)
    value = html.escape(value)
    value = re.sub(r'\*\*(.+?)\*\*', r'<strong>\1</strong>', value)
    return re.sub(r'\x00(\d+)\x00', lambda match: tokens[int(match[1])], value)


def render(markdown):
    lines = markdown.splitlines()
    output, headings = [], []
    index = 0
    while index < len(lines):
        line = lines[index]
        if not line.strip() or line.startswith('<!--'):
            index += 1
            continue
        if line.startswith('```'):
            index += 1
            code = []
            while index < len(lines) and not lines[index].startswith('```'):
                code.append(lines[index])
                index += 1
            output.append('<pre dir="ltr"><code>' + html.escape('\n'.join(code)) + '</code></pre>')
            index += 1
            continue
        match = re.match(r'^(#{1,3}) (.+)', line)
        if match:
            level = len(match[1])
            anchor = f'section-{len(headings) + 1}'
            headings.append((level, anchor, match[2]))
            output.append(f'<h{level} id="{anchor}">{inline(match[2])}</h{level}>')
            index += 1
            continue
        if line.startswith('|'):
            table = []
            while index < len(lines) and lines[index].startswith('|'):
                cells = [cell.strip() for cell in lines[index].strip().strip('|').split('|')]
                if not all(re.fullmatch(r':?-+:?', cell) for cell in cells):
                    table.append(cells)
                index += 1
            if table:
                output.append('<div class="table-scroll"><table><thead><tr>' + ''.join('<th>' + inline(cell) + '</th>' for cell in table[0]) + '</tr></thead><tbody>')
                for row in table[1:]:
                    output.append('<tr>' + ''.join('<td>' + inline(cell) + '</td>' for cell in row) + '</tr>')
                output.append('</tbody></table></div>')
            continue
        if re.match(r'^(?:- |\d+\. )', line):
            ordered = bool(re.match(r'^\d+\. ', line))
            tag = 'ol' if ordered else 'ul'
            output.append('<' + tag + '>')
            while index < len(lines) and re.match(r'^(?:- |\d+\. )', lines[index]):
                output.append('<li>' + inline(re.sub(r'^(?:- |\d+\. )', '', lines[index])) + '</li>')
                index += 1
            output.append('</' + tag + '>')
            continue
        paragraph = [line]
        index += 1
        while index < len(lines) and lines[index].strip() and not re.match(r'^(?:#|\||```|<!--|- |\d+\. )', lines[index]):
            paragraph.append(lines[index])
            index += 1
        output.append('<p>' + inline(' '.join(paragraph)) + '</p>')
    return '\n'.join(output), headings


body, headings = render(text)
toc = ''.join(f'<li><a href="#{anchor}">{html.escape(title)}</a></li>' for level, anchor, title in headings if level == 2)
navigation = '<nav aria-label="فهرس التقرير"><strong>فهرس التقرير</strong><ol>' + toc + '</ol></nav>'
body = body.replace('<h2 ', navigation + '<h2 ', 1)
css = '''
:root{color-scheme:light;--ink:#172a38;--accent:#18516a;--muted:#526574;--line:#d6e0e5}
*{box-sizing:border-box}html{scroll-behavior:smooth}body{margin:0;background:#edf2f5;color:var(--ink);font:17px/1.85 "Segoe UI",Tahoma,Arial,sans-serif}
main{max-width:1120px;margin:32px auto;background:#fff;padding:42px 52px;border:1px solid var(--line);border-radius:8px}
.toolbar{display:flex;justify-content:space-between;align-items:center;gap:12px;max-width:1120px;margin:24px auto 0;padding:0 12px;color:var(--muted);font-size:14px}
button{font:inherit;background:var(--accent);border:0;border-radius:5px;color:white;padding:9px 18px;cursor:pointer}
h1{font-size:31px;line-height:1.55;margin:0 0 22px}h2{font-size:25px;margin-top:45px;padding-bottom:8px;border-bottom:1px solid var(--line);color:var(--accent)}
h3{font-size:20px;margin-top:28px}h1,h2,h3{break-after:avoid;scroll-margin-top:24px}p{margin:12px 0}li{margin:7px 0}
a{color:#145876;text-decoration-thickness:1px;text-underline-offset:3px;overflow-wrap:anywhere}code{font:14px/1.6 Consolas,"Courier New",monospace;background:#eff4f7;border-radius:3px;padding:2px 4px;unicode-bidi:isolate;overflow-wrap:anywhere}
pre{background:#102632;color:#eff8fc;border-radius:6px;padding:18px 22px;white-space:pre-wrap;overflow-wrap:anywhere;line-height:1.6;tab-size:4;text-align:left}
pre code{padding:0;background:transparent;color:inherit;font-size:13px;overflow-wrap:anywhere}.table-scroll{overflow-x:auto;margin:18px 0}
table{width:100%;border-collapse:collapse;font-size:14px;line-height:1.75}th,td{border:1px solid var(--line);padding:10px 12px;text-align:right;vertical-align:top;overflow-wrap:anywhere}
th{background:#e8f0f4;color:#163f53;font-weight:650}tr:nth-child(even) td{background:#f8fafb}td a{font-size:13px;unicode-bidi:plaintext}
thead{display:table-header-group}tr{break-inside:avoid}nav{background:#f5f8fa;border:1px solid var(--line);padding:15px 24px;margin:30px 0;border-radius:6px}nav ol{columns:2;column-gap:35px;font-size:14px;list-style:none;padding-inline-start:0}nav li{break-inside:avoid}
.note{color:var(--muted);font-size:14px}footer{margin-top:42px;border-top:1px solid var(--line);padding-top:15px;color:var(--muted);font-size:13px}
@media(max-width:760px){main{margin:12px;padding:22px 18px}.toolbar{margin:14px 12px}nav ol{columns:1}body{font-size:16px}h1{font-size:25px}table{font-size:13px}}
@page{size:A4;margin:17mm 15mm}@media print{body{background:white;font-size:11pt;line-height:1.65}main{border:0;margin:0;max-width:none;padding:0}.toolbar,nav{display:none}h1{font-size:21pt}h2{font-size:16pt;margin-top:24pt}h3{font-size:13pt}table{font-size:8.5pt;line-height:1.5}th,td{padding:5pt}code{font-size:8.5pt}pre{background:#f1f5f7!important;color:#172a38!important;border:1px solid #d6e0e5;padding:9pt;break-inside:avoid}pre code{font-size:8pt}a{color:inherit}p{orphans:3;widows:3}.table-scroll{overflow:visible}}
'''
document = '<!doctype html><html lang="ar" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>تقرير المتطلب الأول ونتائج Apache JMeter</title><style>' + css + '</style></head><body>'
document += '<div class="toolbar"><span>distributed-ecommerce-platform — 15 كانون الأول 2026</span><button onclick="window.print()">طباعة / حفظ PDF</button></div><main>'
document += body
document += '<footer>أُعد التقرير من الكود المحلي وأدلة JMeter المحفوظة. النسب خاصة بالمقاييس المحددة ولا تمثل ضماناً عاماً للأمان أو الأداء.</footer></main></body></html>'
REPORT.with_suffix('.html').write_text(document, encoding='utf-8')
print(f'Updated {REPORT.relative_to(REPO)} and {REPORT.with_suffix(".html").relative_to(REPO)}; {len(manifest["files"])} audited files, {len(headings)} headings.')
