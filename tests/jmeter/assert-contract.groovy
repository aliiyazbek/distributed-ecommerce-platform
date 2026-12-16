import groovy.json.JsonSlurper

int expected = Integer.parseInt(args[0])
boolean problemExpected = args.length > 1 && args[1] == 'problem'
def failures = []
def headers = [:]
prev.getResponseHeaders().eachLine { line ->
    int colon = line.indexOf(':')
    if (colon > 0) headers[line.substring(0, colon).trim().toLowerCase(Locale.ROOT)] = line.substring(colon + 1).trim()
}
boolean statusOk = prev.getResponseCode() == expected.toString()
if (!statusOk) failures << "Expected HTTP ${expected}; got ${prev.getResponseCode()}"
boolean schemaOk = true
def body
try { body = new JsonSlurper().parseText(prev.getResponseDataAsString()) }
catch (Exception ignored) { schemaOk = false }
if (problemExpected) {
    schemaOk = schemaOk && (headers['content-type'] ?: '').startsWith('application/problem+json') &&
        body instanceof Map && body.status == expected &&
        ['type', 'title', 'detail', 'instance', 'correlationId'].every { body[it] instanceof String && !body[it].isEmpty() } &&
        body.correlationId == headers['x-correlation-id'] &&
        body.instance == prev.getURL().getPath()
    if (!schemaOk) failures << 'ProblemDetails schema/content-type/correlation mismatch'
}
boolean headersOk = ['x-content-type-options': 'nosniff', 'x-frame-options': 'DENY',
    'referrer-policy': 'no-referrer', 'permissions-policy': 'camera=(), microphone=(), geolocation=()']
    .every { key, value -> headers[key] == value } && headers['x-instance-id'] && headers['x-correlation-id']
if (!headersOk) failures << 'Missing or incorrect security/observability headers'
if (expected == 429 && !((headers['retry-after'] ?: '') ==~ /[1-9][0-9]*/)) failures << 'Retry-After must be a positive number'
vars.put('expected_code', expected.toString())
vars.put('status_ok', statusOk.toString())
vars.put('schema_ok', problemExpected ? schemaOk.toString() : 'not_applicable')
vars.put('headers_ok', headersOk.toString())
vars.put('instance_id', headers['x-instance-id'] ?: '')
// Expected 4xx responses are successful security checks, not transport failures.
prev.setSuccessful(failures.isEmpty())
AssertionResult.setFailure(!failures.isEmpty())
if (failures) AssertionResult.setFailureMessage(failures.join('; '))
