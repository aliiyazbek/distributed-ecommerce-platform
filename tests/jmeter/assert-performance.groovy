import groovy.json.JsonSlurper

def body
try { body = new JsonSlurper().parseText(prev.getResponseDataAsString()) }
catch (Exception ignored) { }
boolean valid = prev.getResponseCode() == '200' && body instanceof Map && body.items instanceof List && body.hasNextPage instanceof Boolean
AssertionResult.setFailure(!valid)
if (!valid) AssertionResult.setFailureMessage('Comparable performance samples must return HTTP 200 and the original paginated orders payload.')
prev.setSuccessful(valid)
