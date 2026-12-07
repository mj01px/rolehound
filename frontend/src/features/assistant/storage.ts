/**
 * Where the Hound conversation is kept: only in this tab, so closing it ends the conversation
 * and nothing goes to the server. The version changes when the bot's copy changes, so an old
 * conversation starts over with the new words.
 */
export const STORAGE_KEY = 'rolehound.hound.v3'
