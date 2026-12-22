import { randomBytes } from 'node:crypto'
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { dirname } from 'node:path'
import { fileURLToPath } from 'node:url'

export const port = Number(process.env.E2E_PORT ?? 5090)

// Accounts are seeded once per database, so the generated password is kept beside the tests. The file is ignored by git.
const file = fileURLToPath(new URL('../.auth/password', import.meta.url))
function stored() {
  if (existsSync(file)) return readFileSync(file, 'utf8')
  mkdirSync(dirname(file), { recursive: true })
  const created = `Pf1-${randomBytes(12).toString('hex')}`
  writeFileSync(file, created)
  return created
}
export const password = (process.env.E2E_PASSWORD ??= stored())
