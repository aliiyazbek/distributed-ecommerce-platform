String kind = args[0]
String name = kind == 'svg' ? 'blocked.svg' : 'spoof.png'
String content = kind == 'oversize' ? ('x' * (5 * 1024 * 1024 + 1)) : (kind == 'svg' ? '<svg/>' : '<html>not an image</html>')
def fields = [Name: 'Rejected upload', Description: 'JMeter validation check', Price: '1', Category: 'Home']
def parts = fields.collect { key, value -> "--Req1Boundary\r\nContent-Disposition: form-data; name=\"${key}\"\r\n\r\n${value}\r\n" }.join('')
parts += "--Req1Boundary\r\nContent-Disposition: form-data; name=\"Image\"; filename=\"${name}\"\r\nContent-Type: image/png\r\n\r\n${content}\r\n--Req1Boundary--\r\n"
vars.put('uploadBody', parts)
