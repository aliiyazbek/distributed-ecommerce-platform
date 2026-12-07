import { spawn } from 'node:child_process'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { P, docker, container } from './lib.mjs'

const dir = path.dirname(fileURLToPath(import.meta.url))
const [rate = '30', seconds = '180', stopAfter, target = 'api-2'] = process.argv.slice(2)
const started = Date.now()
const k6 = spawn('docker', ['run', '--rm', '--network', `${P}_default`, '-e', `RATE=${rate}`, '-e', `SECONDS=${seconds}`,
  '-v', `${dir}:/scripts`, 'grafana/k6', 'run', '--quiet', '/scripts/load.js'], { stdio: 'inherit' })
if (stopAfter) setTimeout(() => {
  docker('stop', container(target))
  console.log(`\n>>> +${Math.round((Date.now() - started) / 1000)} s  stopped ${target} (start it again with: docker compose start ${target})`)
}, Number(stopAfter) * 1000)
k6.on('exit', code => console.log(`k6 finished with exit code ${code} after ${Math.round((Date.now() - started) / 1000)} s`))
