import 'dotenv/config'

function required(name: string): string {
    const value = process.env[name]?.trim()
    if (!value) {
        throw new Error(`Missing required environment variable: ${name}`)
    }
    return value
}

function optionalInt(name: string, fallback: number): number {
    const raw = process.env[name]?.trim()
    if (!raw) return fallback
    const value = Number.parseInt(raw, 10)
    if (!Number.isFinite(value) || value <= 0) {
        throw new Error(`Environment variable ${name} must be a positive integer, got "${raw}"`)
    }
    return value
}

function optionalBool(name: string, fallback: boolean): boolean {
    const raw = process.env[name]?.trim().toLowerCase()
    if (!raw) return fallback
    return ['1', 'true', 'yes', 'on'].includes(raw)
}

/** "2.3000.1056670190" -> [2, 3000, 1056670190]; empty -> undefined (resolve automatically). */
function optionalWaVersion(name: string): [number, number, number] | undefined {
    const raw = process.env[name]?.trim()
    if (!raw) return undefined
    const match = /^(\d+)[.,](\d+)[.,](\d+)$/.exec(raw)
    if (!match) throw new Error(`Environment variable ${name} must look like 2.3000.1056670190, got "${raw}"`)
    return [Number(match[1]), Number(match[2]), Number(match[3])]
}

function loadConfig() {
    const aiApiUrl = required('AI_API_URL').replace(/\/+$/, '')
    try {
        new URL(aiApiUrl)
    } catch {
        throw new Error(`AI_API_URL is not a valid URL: "${aiApiUrl}"`)
    }

    const botApiKey = required('BOT_API_KEY')
    if (botApiKey.length < 16) {
        throw new Error('BOT_API_KEY must be at least 16 characters long')
    }

    return Object.freeze({
        port: optionalInt('PORT', 3000),
        logLevel: process.env.LOG_LEVEL?.trim() || 'info',

        aiApiUrl,
        aiApiKey: process.env.AI_API_KEY?.trim() || undefined,
        // The local LLM takes ~10-50 s per reply, and replies to different users are generated one at a time.
        // Node's fetch gives up on its own after 300 s without response headers, so stay below that.
        aiTimeoutMs: Math.min(optionalInt('AI_TIMEOUT_MS', 180_000), 295_000),

        botApiKey,

        authDir: process.env.AUTH_DIR?.trim() || 'auth_state',
        ignoreGroups: optionalBool('IGNORE_GROUPS', true),
        waVersion: optionalWaVersion('WA_VERSION'),

        broadcastMaxRecipients: optionalInt('BROADCAST_MAX_RECIPIENTS', 100),
        broadcastDelayMs: optionalInt('BROADCAST_DELAY_MS', 1_500),

        fallbackMessage:
            process.env.FALLBACK_MESSAGE?.trim() ||
            "I'm experiencing high traffic right now, please try again shortly.",
    })
}

export type Config = ReturnType<typeof loadConfig>

export const config: Config = loadConfig()
