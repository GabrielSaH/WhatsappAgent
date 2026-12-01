import { config } from '../config.js'

export class AiClientError extends Error {
    constructor(message: string, cause?: unknown) {
        super(message, { cause })
        this.name = 'AiClientError'
    }
}

/**
 * Body of `POST ${AI_API_URL}/chat`, the FinanceAgent API's synchronous chat endpoint
 * (`POST /api/agent/chat`). The agent answers in the same HTTP response.
 */
export interface ChatRequest {
    /**
     * The sender's phone number, digits only with country code (e.g. "5547999999999"). The agent uses it as the
     * conversation key and to request the user's data from the financial DB API. When WhatsApp hides the number
     * (LID-only sender), this is the raw `...@lid` JID instead, which the agent never sends to the DB API.
     */
    userId: string
    message: string
    /** WhatsApp display name ("pushName"), if known. */
    senderName?: string
    /** WhatsApp message id, for correlating gateway and agent logs. */
    messageId?: string
}

/** The agent's request limits (see AgentChatRequest in the FinanceAgent API). */
const MAX_MESSAGE_LENGTH = 4096
const MAX_SENDER_NAME_LENGTH = 100
const MAX_MESSAGE_ID_LENGTH = 200

/**
 * Field names accepted for the reply text in the AI API's JSON response, in order of
 * preference. The FinanceAgent API answers with `reply`.
 */
const REPLY_FIELDS = ['reply', 'response', 'answer', 'message', 'text'] as const

/**
 * Sends a user message to the FinanceAgent API (`POST ${AI_API_URL}/chat`), waits for the
 * agent to answer, and returns the reply text. Throws AiClientError on timeout, non-2xx
 * status, or a response without a usable reply.
 */
export async function askAi(request: ChatRequest): Promise<string> {
    const headers: Record<string, string> = {
        'Content-Type': 'application/json',
        Accept: 'application/json',
    }
    if (config.aiApiKey) {
        headers.Authorization = `Bearer ${config.aiApiKey}`
    }

    const body: ChatRequest = {
        userId: request.userId,
        message: request.message.slice(0, MAX_MESSAGE_LENGTH),
        senderName: request.senderName?.trim().slice(0, MAX_SENDER_NAME_LENGTH) || undefined,
        messageId: request.messageId?.slice(0, MAX_MESSAGE_ID_LENGTH) || undefined,
    }

    let res: Response
    try {
        res = await fetch(`${config.aiApiUrl}/chat`, {
            method: 'POST',
            headers,
            body: JSON.stringify(body),
            signal: AbortSignal.timeout(config.aiTimeoutMs),
        })
    } catch (err) {
        const reason = err instanceof Error && err.name === 'TimeoutError' ? `timed out after ${config.aiTimeoutMs}ms` : 'request failed'
        throw new AiClientError(`AI API ${reason}`, err)
    }

    if (!res.ok) {
        const text = await res.text().catch(() => '')
        throw new AiClientError(`AI API responded with HTTP ${res.status}: ${text.slice(0, 500)}`)
    }

    let data: unknown
    try {
        data = await res.json()
    } catch (err) {
        throw new AiClientError('AI API returned invalid JSON', err)
    }

    const reply = extractReply(data)
    if (!reply) {
        throw new AiClientError(`AI API response has no reply text (expected one of: ${REPLY_FIELDS.join(', ')})`)
    }
    return reply
}

function extractReply(data: unknown): string | null {
    if (typeof data === 'string') return data.trim() || null
    if (!data || typeof data !== 'object') return null

    for (const field of REPLY_FIELDS) {
        const value = (data as Record<string, unknown>)[field]
        if (typeof value === 'string' && value.trim()) return value.trim()
    }
    return null
}
