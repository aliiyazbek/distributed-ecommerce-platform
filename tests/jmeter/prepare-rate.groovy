int index = Integer.parseInt(vars.get('rateIndex') ?: '0')
def routes = ['/api/v1/users/login', '/api/users/register', '/api/v1/users/register', '/api/users/login', '/api/v1.0/users/login', '/api/users/register', '/api/v1/users/login']
vars.put('authPath', routes[index % routes.size()])
vars.put('expectedCode', index < 5 ? '400' : '429')
vars.put('rateIndex', (index + 1).toString())
