import groovy.json.JsonOutput
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec
import java.nio.charset.StandardCharsets

def encoder = Base64.urlEncoder.withoutPadding()
def sign = { String role, Map changes = [:] ->
    def key = System.getenv('JMETER_JWT_KEY') ?: 'super_secret_key_that_must_be_at_least_32_characters_long_for_hs256!'
    long now = System.currentTimeMillis().intdiv(1000)
    def claims = [sub: role == 'Admin' ? '22222222-2222-4222-8222-222222222222' : '11111111-1111-4111-8111-111111111111',
        email: 'jmeter@test.local', role: role, iss: System.getenv('JMETER_JWT_ISSUER') ?: 'ecommerce-api',
        aud: System.getenv('JMETER_JWT_AUDIENCE') ?: 'ecommerce-clients', nbf: now - 5, exp: now + 3600]
    claims.putAll(changes)
    def payload = encoder.encodeToString(JsonOutput.toJson([alg: 'HS256', typ: 'JWT']).getBytes(StandardCharsets.UTF_8)) + '.' +
        encoder.encodeToString(JsonOutput.toJson(claims).getBytes(StandardCharsets.UTF_8))
    def mac = Mac.getInstance('HmacSHA256')
    mac.init(new SecretKeySpec(key.getBytes(StandardCharsets.UTF_8), 'HmacSHA256'))
    payload + '.' + encoder.encodeToString(mac.doFinal(payload.getBytes(StandardCharsets.US_ASCII)))
}
boolean development = props.getProperty('devTokens', '0') == '1'
def admin = System.getenv('JMETER_ADMIN_TOKEN')
def customer = System.getenv('JMETER_CUSTOMER_TOKEN')
if ((!admin || !customer) && !development)
    throw new IllegalStateException('Provide JMETER_ADMIN_TOKEN and JMETER_CUSTOMER_TOKEN, or explicitly enable devTokens=1 for a local Development API.')
props.setProperty('adminToken', admin ?: sign('Admin'))
props.setProperty('customerToken', customer ?: sign('Customer'))
if (development) {
    props.setProperty('expiredToken', sign('Customer', [exp: 1]))
    props.setProperty('wrongIssuerToken', sign('Customer', [iss: 'wrong-issuer']))
    props.setProperty('wrongAudienceToken', sign('Customer', [aud: 'wrong-audience']))
    props.setProperty('badSubjectToken', sign('Customer', [sub: 'malformed']))
}
SampleResult.setResponseCode('200')
SampleResult.setResponseMessage('Initialized credentials in memory; no token saved in results')
SampleResult.setSuccessful(true)
