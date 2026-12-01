/**
 * Phone number / JID helpers.
 *
 * WhatsApp user JIDs have the form `<countrycode><number>@s.whatsapp.net`,
 * with digits only (no "+", spaces, dashes or parentheses).
 */

const USER_SERVER = '@s.whatsapp.net'

// E.164 allows at most 15 digits; anything under 8 can't be a real international number.
const MIN_DIGITS = 8
const MAX_DIGITS = 15

/** Strip everything that isn't a digit ("+55 (47) 99999-9999" -> "5547999999999"). */
export function sanitizePhone(input: string): string {
    return input.replace(/\D/g, '')
}

export function isValidPhone(digits: string): boolean {
    return /^\d+$/.test(digits) && digits.length >= MIN_DIGITS && digits.length <= MAX_DIGITS && !digits.startsWith('0')
}

/**
 * Turns user input into a WhatsApp user JID, or returns null if it can't be a valid number.
 * Accepts raw numbers in any common format, or an already-formed `...@s.whatsapp.net` JID.
 */
export function toJid(input: unknown): string | null {
    if (typeof input !== 'string' && typeof input !== 'number') return null
    const raw = String(input).trim()

    const base = raw.endsWith(USER_SERVER) ? raw.slice(0, -USER_SERVER.length) : raw
    if (base.includes('@')) return null

    const digits = sanitizePhone(base)
    return isValidPhone(digits) ? `${digits}${USER_SERVER}` : null
}
