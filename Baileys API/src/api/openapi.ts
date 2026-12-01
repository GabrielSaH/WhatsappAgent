/**
 * OpenAPI 3 description of the gateway's HTTP API. Served as JSON at /openapi.json
 * and rendered as an interactive page (Swagger UI) at /docs.
 */
const errorResponse = (description: string, example: Record<string, unknown>) => ({
    description,
    content: {
        'application/json': {
            schema: { $ref: '#/components/schemas/Error' },
            example: { success: false, ...example },
        },
    },
})

export const openApiSpec = {
    openapi: '3.0.3',
    info: {
        title: 'WhatsApp Gateway API',
        version: '1.0.0',
        description: [
            'Send WhatsApp messages from other services.',
            '',
            '**How to use this page:** click **Authorize**, paste your `BOT_API_KEY` (only the key, without "Bearer"),',
            'then open an endpoint, click **Try it out**, edit the body and press **Execute**.',
            '',
            'Check `GET /health` first: sending only works when `whatsapp` is `"open"`.',
        ].join('\n'),
    },
    tags: [
        { name: 'Status', description: 'Service and WhatsApp connection status' },
        { name: 'Messages', description: 'Outbound (proactive) messages. Require the API key.' },
    ],
    components: {
        securitySchemes: {
            bearerAuth: { type: 'http', scheme: 'bearer', description: 'The BOT_API_KEY from your .env' },
        },
        schemas: {
            Error: {
                type: 'object',
                properties: {
                    success: { type: 'boolean', example: false },
                    error: { type: 'string' },
                },
            },
        },
    },
    paths: {
        '/health': {
            get: {
                tags: ['Status'],
                summary: 'Check whether the gateway is connected to WhatsApp',
                description:
                    '`whatsapp` is one of: `connecting`, `qr` (waiting for you to scan the QR code in the logs), `open` (ready), `closed` (reconnecting), `logged_out`, `stopped`.',
                responses: {
                    200: {
                        description: 'Connected and ready to send',
                        content: { 'application/json': { example: { status: 'ok', whatsapp: 'open' } } },
                    },
                    503: {
                        description: 'Running, but WhatsApp is not connected yet',
                        content: { 'application/json': { example: { status: 'degraded', whatsapp: 'qr' } } },
                    },
                },
            },
        },
        '/api/messages/send': {
            post: {
                tags: ['Messages'],
                summary: 'Send a text message to one phone number',
                security: [{ bearerAuth: [] }],
                requestBody: {
                    required: true,
                    content: {
                        'application/json': {
                            schema: {
                                type: 'object',
                                required: ['phone', 'message'],
                                properties: {
                                    phone: {
                                        type: 'string',
                                        description: 'Country code + area code + number. Formatting characters (+, spaces, dashes, parentheses) are ignored.',
                                        example: '5547999999999',
                                    },
                                    message: { type: 'string', maxLength: 4096, example: 'Hello, this is an autonomous system reminder.' },
                                },
                            },
                        },
                    },
                },
                responses: {
                    200: {
                        description: 'Message handed to WhatsApp',
                        content: {
                            'application/json': {
                                example: { success: true, messageId: '3EB0C431D5A1B2C3D4E5', jid: '554799999999@s.whatsapp.net' },
                            },
                        },
                    },
                    400: errorResponse('Missing or invalid phone/message, or malformed JSON', { error: '"phone" is required' }),
                    401: errorResponse('Missing or wrong API key', { error: 'Unauthorized' }),
                    404: errorResponse('The number is not registered on WhatsApp', { error: '5547999999999 is not registered on WhatsApp' }),
                    502: errorResponse('WhatsApp rejected or failed the send', { error: 'Failed to send message via WhatsApp' }),
                    503: errorResponse('WhatsApp is not connected', { error: 'WhatsApp is not connected', state: 'qr' }),
                },
            },
        },
        '/api/messages/broadcast': {
            post: {
                tags: ['Messages'],
                summary: 'Send the same text to several numbers (one at a time, with a delay)',
                description:
                    'Recipients are messaged sequentially with `BROADCAST_DELAY_MS` between them, so the request takes roughly that long per number. Duplicate numbers are sent once.',
                security: [{ bearerAuth: [] }],
                requestBody: {
                    required: true,
                    content: {
                        'application/json': {
                            schema: {
                                type: 'object',
                                required: ['phones', 'message'],
                                properties: {
                                    phones: { type: 'array', items: { type: 'string' }, example: ['5547999999999', '5511988888888'] },
                                    message: { type: 'string', maxLength: 4096, example: 'Your invoice is due tomorrow.' },
                                },
                            },
                        },
                    },
                },
                responses: {
                    200: {
                        description: 'Broadcast finished; check `results` per recipient',
                        content: {
                            'application/json': {
                                example: {
                                    success: false,
                                    sent: 1,
                                    failed: 1,
                                    results: [
                                        { phone: '5547999999999', success: true, messageId: '3EB0C431D5A1B2C3D4E5' },
                                        { phone: '5511988888888', success: false, error: 'Not on WhatsApp' },
                                    ],
                                },
                            },
                        },
                    },
                    400: errorResponse('Invalid input', { error: 'Some phone numbers are invalid', invalid: ['abc'] }),
                    401: errorResponse('Missing or wrong API key', { error: 'Unauthorized' }),
                    503: errorResponse('WhatsApp is not connected', { error: 'WhatsApp is not connected', state: 'qr' }),
                },
            },
        },
    },
} as const
