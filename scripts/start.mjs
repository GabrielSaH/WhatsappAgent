#!/usr/bin/env node
/**
 * FintechTCC launcher: builds and starts the FinanceAgent API and the WhatsApp gateway (Baileys API)
 * together, both configured from the root .env, with their logs merged into this terminal.
 *
 *   npm start          (or ./start.sh on Linux/macOS, start.cmd on Windows)
 *
 * Ctrl+C stops everything. If one service exits, the others are stopped too.
 */
import { spawn } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import { existsSync, readFileSync, readdirSync, writeFileSync } from 'node:fs'
import path from 'node:path'
import readline from 'node:readline'
import { setTimeout as sleep } from 'node:timers/promises'
import { fileURLToPath } from 'node:url'

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')
const ENV_FILE = path.join(ROOT, '.env')
const AGENT_DIR = path.join(ROOT, 'Agent API')
const AGENT_PROJECT_DIR = path.join(AGENT_DIR, 'src', 'FinanceAgent.Api')
const AGENT_DLL = path.join(AGENT_PROJECT_DIR, 'bin', 'Release', 'net10.0', 'FinanceAgent.Api.dll')
const BOT_DIR = path.join(ROOT, 'Baileys API')
const MOCK_DB_SCRIPT = path.join(ROOT, 'tools', 'mock-db-api', 'server.mjs')
const IS_WINDOWS = process.platform === 'win32'
const FORCE_KILL_AFTER_MS = 10_000

// ---------------------------------------------------------------------------------------------------------
// Output
// ---------------------------------------------------------------------------------------------------------
const useColor = process.stdout.isTTY && !process.env.NO_COLOR
const paint = (code) => (text) => (useColor ? `\x1b[${code}m${text}\x1b[0m` : text)
const bold = paint('1'), dim = paint('2'), red = paint('31'), green = paint('32'), yellow = paint('33')
const TAGS = { launcher: paint('1;37'), agent: paint('35'), bot: paint('36'), db: paint('34') }
const tag = (name) => (TAGS[name] ?? bold)(`[${name}]`.padEnd(10))

const say = (message) => console.log(`${tag('launcher')} ${message}`)
const fail = (message) => {
    console.error(`${tag('launcher')} ${red(message)}`)
    process.exit(1)
}

const PINO_LEVELS = { 10: 'TRACE', 20: 'DEBUG', 30: 'INFO', 40: 'WARN', 50: 'ERROR', 60: 'FATAL' }

/** The gateway logs JSON lines (pino); render them as one readable line each. Other lines pass through. */
function prettyLine(line) {
    if (!line.startsWith('{')) return line
    let entry
    try {
        entry = JSON.parse(line)
    } catch {
        return line
    }
    if (typeof entry.level !== 'number' || typeof entry.msg !== 'string') return line

    const { level, time, msg, module, service: _s, pid: _p, hostname: _h, ...rest } = entry
    const when = new Date(time ?? Date.now()).toTimeString().slice(0, 8)
    const name = PINO_LEVELS[level] ?? String(level)
    const levelText = level >= 50 ? red(name) : level >= 40 ? yellow(name) : name
    const fields = Object.entries(rest).map(([key, value]) => `${key}=${formatValue(value)}`).join(' ')
    return `${dim(when)} ${levelText} ${module ? dim(`${module}: `) : ''}${msg}${fields ? ` ${dim(fields)}` : ''}`
}

function formatValue(value) {
    if (value && typeof value === 'object') {
        if (typeof value.message === 'string') return JSON.stringify(value.message) // serialized errors
        const json = JSON.stringify(value)
        return json.length > 200 ? `${json.slice(0, 200)}…` : json
    }
    return typeof value === 'string' && /\s/.test(value) ? JSON.stringify(value) : String(value)
}

function pipeOutput(name, child) {
    for (const stream of [child.stdout, child.stderr]) {
        readline.createInterface({ input: stream }).on('line', (line) => console.log(`${tag(name)} ${prettyLine(line)}`))
    }
}

// ---------------------------------------------------------------------------------------------------------
// Configuration (root .env)
// ---------------------------------------------------------------------------------------------------------
function parseEnvFile(file) {
    const values = {}
    if (!existsSync(file)) return values
    for (const line of readFileSync(file, 'utf8').split(/\r?\n/)) {
        const match = /^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?)\s*$/.exec(line)
        if (!match) continue
        let value = match[2]
        if (/^(["']).*\1$/.test(value)) value = value.slice(1, -1)
        else value = value.replace(/\s+#.*$/, '')
        values[match[1]] = value
    }
    return values
}

const newKey = () => randomBytes(24).toString('hex')

/** First run: create .env from .env.example with fresh keys (keeping the gateway's existing BOT_API_KEY). */
function ensureEnvFile() {
    if (existsSync(ENV_FILE)) return
    const example = readFileSync(path.join(ROOT, '.env.example'), 'utf8')
    const existingBotKey = parseEnvFile(path.join(BOT_DIR, '.env')).BOT_API_KEY?.trim()
    const reuseBotKey = existingBotKey && existingBotKey.length >= 16 && existingBotKey !== 'secret_token_for_outbound_requests'

    writeFileSync(
        ENV_FILE,
        example
            .replace(/^BOT_API_KEY=$/m, `BOT_API_KEY=${reuseBotKey ? existingBotKey : newKey()}`)
            .replace(/^AGENT_API_KEY=$/m, `AGENT_API_KEY=${newKey()}`),
        { mode: 0o600 },
    )
    say(`Created ${bold('.env')} with new API keys${reuseBotKey ? ' (BOT_API_KEY kept from "Baileys API/.env")' : ''}.`)
}

const DATA_MODES = { none: 'None', sample: 'Sample', mock: 'Mock', http: 'Http' }

function loadConfig() {
    ensureEnvFile()
    const file = parseEnvFile(ENV_FILE)
    const get = (name, fallback = '') => String(process.env[name] ?? file[name] ?? fallback).trim()
    const port = (name, fallback) => {
        const value = Number(get(name, fallback) || fallback)
        if (!Number.isInteger(value) || value < 1 || value > 65535) fail(`${name} must be a port number (1-65535).`)
        return value
    }

    const cfg = {
        botPort: port('BOT_PORT', 3000),
        agentPort: port('AGENT_PORT', 5080),
        mockDbPort: port('MOCK_DB_PORT', 8080),
        botApiKey: get('BOT_API_KEY'),
        agentApiKey: get('AGENT_API_KEY'),
        agentTimeoutMs: get('AGENT_TIMEOUT_MS', '180000'),
        dataMode: DATA_MODES[get('FINANCIAL_DATA_MODE', 'None').toLowerCase()],
        dataUrl: get('FINANCIAL_DATA_URL').replace(/\/+$/, ''),
        dataApiKey: get('FINANCIAL_DATA_API_KEY'),
        dataApiKeyHeader: get('FINANCIAL_DATA_API_KEY_HEADER', 'X-Api-Key') || 'X-Api-Key',
        dataPath: get('FINANCIAL_DATA_PATH', '/users/{phone}/financial-snapshot') || '/users/{phone}/financial-snapshot',
        llmBackend: get('LLM_BACKEND'),
        authDir: get('WHATSAPP_AUTH_DIR'),
    }

    if (cfg.botApiKey.length < 16) fail('BOT_API_KEY in .env must be at least 16 characters (openssl rand -hex 32).')
    if (cfg.agentApiKey.length < 16) fail('AGENT_API_KEY in .env must be at least 16 characters (openssl rand -hex 32).')
    if (!cfg.dataMode) fail('FINANCIAL_DATA_MODE must be one of: None, Sample, Mock, Http.')
    if (cfg.dataMode === 'Http' && !/^https?:\/\//.test(cfg.dataUrl)) fail('FINANCIAL_DATA_MODE=Http needs FINANCIAL_DATA_URL (http://...).')
    if (!/^\d+$/.test(cfg.agentTimeoutMs)) fail('AGENT_TIMEOUT_MS must be a number of milliseconds.')
    if (cfg.llmBackend && !/^(cpu|vulkan)$/i.test(cfg.llmBackend)) fail('LLM_BACKEND must be Cpu or Vulkan (or empty).')
    const ports = [cfg.botPort, cfg.agentPort, ...(cfg.dataMode === 'Mock' ? [cfg.mockDbPort] : [])]
    if (new Set(ports).size !== ports.length) fail('BOT_PORT, AGENT_PORT and MOCK_DB_PORT must be different.')
    if (cfg.dataMode === 'Mock') cfg.dataUrl = `http://localhost:${cfg.mockDbPort}`
    return cfg
}

/** The environment of each service, derived from the shared settings so both sides always match. */
function serviceEnvironments(cfg) {
    const agentUrl = `http://localhost:${cfg.agentPort}`
    const botUrl = `http://localhost:${cfg.botPort}`

    const agent = {
        ASPNETCORE_ENVIRONMENT: 'Production',
        ASPNETCORE_URLS: agentUrl,
        // One line per log entry, so the merged output stays readable. (FormatterName must be set explicitly,
        // otherwise .NET ignores FormatterOptions.)
        Logging__Console__FormatterName: 'simple',
        Logging__Console__FormatterOptions__SingleLine: 'true',
        Logging__Console__FormatterOptions__TimestampFormat: 'HH:mm:ss ',
        ApiSecurity__InboundApiKey: cfg.agentApiKey,
        WhatsApp__Mode: 'Http',
        WhatsApp__BaseUrl: botUrl,
        WhatsApp__SendMessagePath: '/api/messages/send',
        WhatsApp__ApiKey: cfg.botApiKey,
        WhatsApp__ApiKeyHeader: 'Authorization',
        FinancialData__Mode: cfg.dataMode === 'Mock' ? 'Http' : cfg.dataMode,
        ...(cfg.dataMode === 'Http' || cfg.dataMode === 'Mock'
            ? {
                  FinancialData__BaseUrl: cfg.dataUrl,
                  FinancialData__SnapshotPathTemplate: cfg.dataPath,
                  FinancialData__ApiKey: cfg.dataApiKey,
                  FinancialData__ApiKeyHeader: cfg.dataApiKeyHeader,
              }
            : {}),
        ...(cfg.llmBackend ? { Llm__Backend: /^cpu$/i.test(cfg.llmBackend) ? 'Cpu' : 'Vulkan' } : {}),
    }

    const bot = {
        NODE_ENV: 'production',
        PORT: String(cfg.botPort),
        BOT_API_KEY: cfg.botApiKey,
        AI_API_URL: `${agentUrl}/api/agent`,
        AI_API_KEY: cfg.agentApiKey,
        AI_TIMEOUT_MS: cfg.agentTimeoutMs,
        ...(cfg.authDir ? { AUTH_DIR: cfg.authDir } : {}),
    }

    const db = { MOCK_DB_PORT: String(cfg.mockDbPort), MOCK_DB_API_KEY: cfg.dataApiKey }
    return { agent, bot, db }
}

// ---------------------------------------------------------------------------------------------------------
// Build
// ---------------------------------------------------------------------------------------------------------
function run(name, command, args, cwd, options = {}) {
    return new Promise((resolve, reject) => {
        const child = spawn(command, args, { cwd, stdio: ['ignore', 'pipe', 'pipe'], ...options })
        pipeOutput(name, child)
        child.on('error', (err) => reject(new Error(`${name}: could not run "${command}": ${err.message}`)))
        child.on('exit', (code) => (code === 0 ? resolve() : reject(new Error(`${name}: "${command} ${args.join(' ')}" failed (exit code ${code})`))))
    })
}

function checkPrerequisites() {
    const [major] = process.versions.node.split('.').map(Number)
    if (major < 20) fail(`Node.js 20 or newer is required (found ${process.versions.node}).`)

    const modelsDir = path.join(AGENT_DIR, 'models')
    const hasModel = existsSync(modelsDir) && readdirSync(modelsDir).some((f) => f.endsWith('.gguf'))
    if (!hasModel) {
        say(yellow('No LLM model found in "Agent API/models". Download it first (~2.5 GB):'))
        say(yellow('  cd "Agent API" && ./scripts/download-model.sh'))
        say(yellow('Starting anyway: the agent will answer with its fallback message until a model is available.'))
    }
}

async function build() {
    if (!existsSync(path.join(BOT_DIR, 'node_modules'))) {
        say('Installing the gateway dependencies (npm ci)...')
        await run('bot', 'npm', ['ci', '--no-audit', '--no-fund'], BOT_DIR, { shell: IS_WINDOWS })
    }

    say('Building the agent (dotnet) and the gateway (TypeScript)...')
    await Promise.all([
        run('agent', 'dotnet', ['build', AGENT_PROJECT_DIR, '-c', 'Release', '--nologo', '-v', 'q'], AGENT_DIR),
        run('bot', process.execPath, [path.join(BOT_DIR, 'node_modules', 'typescript', 'bin', 'tsc')], BOT_DIR),
    ])
    if (!existsSync(AGENT_DLL)) throw new Error(`agent build output not found: ${AGENT_DLL}`)
}

// ---------------------------------------------------------------------------------------------------------
// Run
// ---------------------------------------------------------------------------------------------------------
const services = []
let stopping = false
let exitCode = 0

function startService(name, command, args, cwd, env) {
    const child = spawn(command, args, { cwd, env: { ...process.env, ...env }, stdio: ['ignore', 'pipe', 'pipe'] })
    const service = { name, child, exited: false }
    services.push(service)
    pipeOutput(name, child)

    child.on('error', (err) => {
        console.error(`${tag(name)} ${red(`could not start: ${err.message}`)}`)
        service.exited = true
        stopAll(1)
    })
    child.on('exit', (code, signal) => {
        service.exited = true
        if (!stopping) {
            console.error(`${tag(name)} ${red(`exited unexpectedly (${signal ?? `code ${code}`}); stopping everything.`)}`)
            stopAll(1)
        }
        if (services.every((s) => s.exited)) process.exit(exitCode)
    })
}

function stopAll(code) {
    if (stopping) return
    stopping = true
    exitCode = code
    for (const { child, exited } of services) if (!exited) child.kill('SIGTERM')
    setTimeout(() => {
        for (const { child, exited } of services) if (!exited) child.kill('SIGKILL')
        process.exit(exitCode)
    }, FORCE_KILL_AFTER_MS).unref()
    if (services.every((s) => s.exited)) process.exit(exitCode)
}

async function getJson(url) {
    try {
        const res = await fetch(url, { signal: AbortSignal.timeout(2_000) })
        return await res.json()
    } catch {
        return null
    }
}

/** Reports when the agent's model is loaded (or failed to load). */
async function watchAgent(url) {
    let reportedFailure = false
    while (!stopping) {
        const health = await getJson(`${url}/health`)
        if (health?.status === 'Healthy') {
            const native = health.checks?.['local-llm']?.data?.native
            say(green(`✔ Agent ready: model loaded${native ? ` (${native})` : ''}.`))
            return
        }
        if (health?.status === 'Unhealthy' && !reportedFailure) {
            reportedFailure = true
            say(red(`✖ Agent model failed to load: ${health.checks?.['local-llm']?.description ?? 'see the [agent] log'}`))
        }
        await sleep(2_000)
    }
}

/** Reports the WhatsApp connection state: QR code waiting to be scanned, then connected. */
async function watchBot(url) {
    let last
    while (!stopping) {
        const state = (await getJson(`${url}/health`))?.whatsapp
        if (state && state !== last) {
            if (state === 'qr') say(yellow('➜ Scan the QR code above in WhatsApp: Settings > Linked devices > Link a device.'))
            if (state === 'open') say(green('✔ WhatsApp connected: messages to the linked number are now answered by the agent.'))
            if (state === 'logged_out') say(red('✖ WhatsApp session logged out: a new QR code will be shown.'))
            last = state
        }
        await sleep(2_000)
    }
}

async function main() {
    process.chdir(ROOT)
    const cfg = loadConfig()
    const env = serviceEnvironments(cfg)
    checkPrerequisites()
    await build()

    const agentUrl = `http://localhost:${cfg.agentPort}`
    const botUrl = `http://localhost:${cfg.botPort}`
    const data = { None: 'none (no DB yet)', Sample: 'built-in sample data', Mock: `mock DB API ${cfg.dataUrl}`, Http: cfg.dataUrl }
    console.log()
    say(bold('FintechTCC'))
    say(`  WhatsApp gateway  ${botUrl}   ${dim('API docs: /docs')}`)
    say(`  Finance agent     ${agentUrl}   ${dim(`health: /health, chat: POST /api/agent/chat`)}`)
    say(`  Financial data    ${data[cfg.dataMode]}`)
    say(dim('  Ctrl+C stops everything.'))
    console.log()

    for (const signal of ['SIGINT', 'SIGTERM']) {
        process.on(signal, () => {
            if (!stopping) say('Stopping...')
            stopAll(0)
        })
    }

    if (cfg.dataMode === 'Mock') startService('db', process.execPath, [MOCK_DB_SCRIPT], ROOT, env.db)
    startService('agent', 'dotnet', [AGENT_DLL], AGENT_PROJECT_DIR, env.agent)
    startService('bot', process.execPath, ['dist/index.js'], BOT_DIR, env.bot)

    void watchAgent(agentUrl)
    void watchBot(botUrl)
}

main().catch((err) => {
    console.error(`${tag('launcher')} ${red(err.message)}`)
    stopAll(1)
    if (services.length === 0) process.exit(1)
})
