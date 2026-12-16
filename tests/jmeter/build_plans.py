"""Generate plugin-free JMeter 5.6.3 plans. Run from any working directory."""
from pathlib import Path
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parent


def string(parent, name, value):
    ET.SubElement(parent, 'stringProp', name=name).text = str(value)


def boolean(parent, name, value):
    ET.SubElement(parent, 'boolProp', name=name).text = str(value).lower()


def pair(parent, tag, name, gui, testclass=None):
    element = ET.SubElement(parent, tag, guiclass=gui, testclass=testclass or tag, testname=name, enabled='true')
    return element, ET.SubElement(parent, 'hashTree')


def js(parent, tag, name, filename, parameters=''):
    element, tree = pair(parent, tag, name, 'TestBeanGUI')
    for key, value in {'scriptLanguage': 'groovy', 'parameters': parameters,
                       'filename': '${__P(scriptDir)}/' + filename, 'cacheKey': 'true', 'script': ''}.items():
        string(element, key, value)
    return element, tree


def plan(name):
    root = ET.Element('jmeterTestPlan', version='1.2', properties='5.0', jmeter='5.6.3')
    tree = ET.SubElement(root, 'hashTree')
    element, children = pair(tree, 'TestPlan', name, 'TestPlanGui')
    boolean(element, 'TestPlan.functional_mode', False)
    boolean(element, 'TestPlan.serialize_threadgroups', True)
    args = ET.SubElement(element, 'elementProp', name='TestPlan.user_defined_variables', elementType='Arguments', guiclass='ArgumentsPanel', testclass='Arguments', enabled='true')
    ET.SubElement(args, 'collectionProp', name='Arguments.arguments')
    setup = group(children, 'Initialize in-memory credentials', setup=True)
    js(setup, 'JSR223Sampler', 'INFO Initialize credentials', 'initialize.groovy')
    return root, children


def group(tree, name, threads='1', loops='1', ramp='1', setup=False):
    tag = 'SetupThreadGroup' if setup else 'ThreadGroup'
    element, children = pair(tree, tag, name, 'SetupThreadGroupGui' if setup else 'ThreadGroupGui')
    string(element, 'ThreadGroup.on_sample_error', 'stoptest' if setup else 'continue')
    loop = ET.SubElement(element, 'elementProp', name='ThreadGroup.main_controller', elementType='LoopController', guiclass='LoopControlPanel', testclass='LoopController', enabled='true')
    boolean(loop, 'LoopController.continue_forever', False)
    string(loop, 'LoopController.loops', loops)
    string(element, 'ThreadGroup.num_threads', threads)
    string(element, 'ThreadGroup.ramp_time', ramp)
    boolean(element, 'ThreadGroup.scheduler', False)
    boolean(element, 'ThreadGroup.same_user_on_next_iteration', True)
    return children


def request(tree, label, path, method='GET', token=None, body=None, expected=200, security=True, content_type='application/json'):
    element, children = pair(tree, 'HTTPSamplerProxy', label, 'HttpTestSampleGui')
    arguments = ET.SubElement(element, 'elementProp', name='HTTPsampler.Arguments', elementType='Arguments')
    collection = ET.SubElement(arguments, 'collectionProp', name='Arguments.arguments')
    if body is not None:
        arg = ET.SubElement(collection, 'elementProp', name='', elementType='HTTPArgument')
        boolean(arg, 'HTTPArgument.always_encode', False)
        string(arg, 'Argument.value', body)
        string(arg, 'Argument.metadata', '=')
        boolean(element, 'HTTPSampler.postBodyRaw', True)
    for key, value in {'domain': '${__P(host,127.0.0.1)}', 'port': '${__P(port,5169)}',
                       'protocol': '${__P(protocol,http)}', 'path': path, 'method': method,
                       'implementation': 'HttpClient4', 'connect_timeout': '5000', 'response_timeout': '10000',
                       'contentEncoding': 'UTF-8'}.items():
        string(element, 'HTTPSampler.' + key, value)
    boolean(element, 'HTTPSampler.follow_redirects', False)
    boolean(element, 'HTTPSampler.auto_redirects', False)
    boolean(element, 'HTTPSampler.use_keepalive', True)
    header, _ = pair(children, 'HeaderManager', 'Request headers', 'HeaderPanel')
    collection = ET.SubElement(header, 'collectionProp', name='HeaderManager.headers')
    headers = {'X-Correlation-ID': 'jmeter-requirement-1', 'Accept': 'application/json, application/problem+json'}
    if token:
        headers['Authorization'] = '${__P(' + token + ')}'
        headers['Authorization'] = 'Bearer ' + headers['Authorization']
    if body is not None:
        headers['Content-Type'] = content_type
    for name, value in headers.items():
        item = ET.SubElement(collection, 'elementProp', name='', elementType='Header')
        string(item, 'Header.name', name)
        string(item, 'Header.value', value)
    if security:
        parameters = f'{expected} ' + ('problem' if str(expected) != '200' else 'json')
        js(children, 'JSR223Assertion', 'Status, RFC 9457, correlation and headers', 'assert-contract.groovy', parameters)
    else:
        js(children, 'JSR223Assertion', 'Comparable successful orders payload', 'assert-performance.groovy')
    return children


def write(root, filename):
    ET.indent(root)
    ET.ElementTree(root).write(ROOT / filename, encoding='UTF-8', xml_declaration=True)


root, tree = plan('Requirement 1 security and compatibility')
main = group(tree, 'Security contract: one user, one pass')
cases = [
    ('01 Anonymous notifications', '/api/v1/notifications/send', 'POST', None, '{}', 401),
    ('02 Customer notifications BFLA', '/api/v1/notifications/send', 'POST', 'customerToken', '{}', 403),
    ('03 Anonymous catalog', '/api/v1/products', 'GET', None, None, 401),
    ('04 Customer product creation BFLA', '/api/v1/products', 'POST', 'customerToken', '{}', 403),
    ('05 Admin order creation BFLA', '/api/v1/orders', 'POST', 'adminToken', '{"items":[]}', 403),
    ('06 Customer status change BFLA', '/api/v1/orders/00000000-0000-4000-8000-000000000001/status', 'PATCH', 'customerToken', '{"status":"Approved"}', 403),
    ('07 Order pagination validation', '/api/v1/orders?page=0', 'GET', 'customerToken', None, 400),
    ('08 Product pagination validation', '/api/v1/products?pageSize=101', 'GET', 'customerToken', None, 400),
    ('09 Missing product', '/api/v1/products/00000000-0000-4000-8000-000000000001', 'GET', 'customerToken', None, 404),
    ('10 Missing order', '/api/v1/orders/00000000-0000-4000-8000-000000000001', 'GET', 'customerToken', None, 404),
    ('11 Admin notification validation', '/api/v1/notifications/send', 'POST', 'adminToken', '{}', 400),
    ('12 Missing route', '/not-an-endpoint', 'GET', 'customerToken', None, 404),
    ('13 Canonical anonymous login validation', '/api/v1/users/login', 'POST', None, '{}', 400),
    ('14 Legacy anonymous register validation', '/api/users/register', 'POST', None, '{}', 400),
    ('15 Admin forbidden from customer hub', '/hubs/orders/negotiate?negotiateVersion=1', 'POST', 'adminToken', None, 403),
    ('16 Customer hub query token', '/hubs/orders/negotiate?negotiateVersion=1&access_token=${__P(customerToken)}', 'POST', None, None, 200),
]
for label, path, method, token, body, expected in cases:
    request(main, 'SEC ' + label, path, method, token, body, expected)
for kind in ['spoof', 'svg', 'oversize']:
    child = request(main, f'SEC Image {kind} rejected', '/api/v1/products/00000000-0000-4000-8000-000000000001',
                    'PUT', 'adminToken', '${uploadBody}', 400, content_type='multipart/form-data; boundary=Req1Boundary')
    js(child, 'JSR223PreProcessor', 'Build invalid multipart upload (missing product, no writes)', 'prepare-upload.groovy', kind)

_, conditional = pair(main, 'IfController', 'BOLA fixture supplied', 'IfControllerPanel')
condition = main[-2]
string(condition, 'IfController.condition', r"${__groovy(props.getProperty('orderId'\,'') != '')}")
boolean(condition, 'IfController.useExpression', True)
boolean(condition, 'IfController.evaluateAll', False)
request(conditional, 'SEC Other customer order BOLA', '/api/v1/orders/${__P(orderId)}', token='customerToken', expected=403)
request(conditional, 'SEC Admin can read other customer order', '/api/v1/orders/${__P(orderId)}', token='adminToken')
_, conditional = pair(main, 'IfController', 'Development-only malformed signed tokens', 'IfControllerPanel')
condition = main[-2]
string(condition, 'IfController.condition', r"${__groovy(props.getProperty('devTokens'\,'0') == '1')}")
boolean(condition, 'IfController.useExpression', True)
boolean(condition, 'IfController.evaluateAll', False)
for token in ['expiredToken', 'wrongIssuerToken', 'wrongAudienceToken', 'badSubjectToken']:
    request(conditional, 'SEC JWT ' + token, '/api/v1/orders?page=0', token=token, expected=401)

rate = group(tree, 'Shared auth rate counter: canonical and legacy')
pause, _ = pair(rate, 'TestAction', 'Wait for the previous auth window to expire', 'TestActionGui')
string(pause, 'ActionProcessor.action', '1')
string(pause, 'ActionProcessor.target', '0')
string(pause, 'ActionProcessor.duration', '11000')
loop, children = pair(rate, 'LoopController', 'Five allowed, two rate limited', 'LoopControlPanel')
boolean(loop, 'LoopController.continue_forever', False)
string(loop, 'LoopController.loops', '7')
child = request(children, 'SEC Shared auth rate limit', '${authPath}', 'POST', body='{}', expected='${expectedCode}')
js(child, 'JSR223PreProcessor', 'Alternate canonical/legacy login/register', 'prepare-rate.groovy')
write(root, 'requirement-1-security.jmx')

root, tree = plan('Requirement 1 comparable read performance')
warm = group(tree, 'Warm up JIT, connections and replica routing', loops='${__P(warmup,30)}')
request(warm, 'WARMUP Orders read', '/api/v1/orders?page=1&pageSize=20', token='adminToken', security=False)
main = group(tree, 'Comparable paginated orders read', threads='${__P(threads,10)}', loops='${__P(loops,50)}', ramp='${__P(ramp,2)}')
request(main, 'PERF Orders read', '/api/v1/orders?page=1&pageSize=20', token='adminToken', security=False)
write(root, 'requirement-1-performance.jmx')
print('Generated security and performance JMX plans.')
