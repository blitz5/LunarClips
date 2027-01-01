const express = require('express');
const crypto = require('crypto');
const { createClient } = require('@libsql/client');

const app = express();
app.use(express.json());

const PORT = process.env.PORT || 3800;
const ADMIN_KEY = process.env.ADMIN_KEY;
const TOKEN_DAYS = 30;

if (!ADMIN_KEY) { console.error('ADMIN_KEY env var is required'); process.exit(1); }

const db = createClient({
  url: process.env.TURSO_URL || 'file:sovereign.db',
  authToken: process.env.TURSO_AUTH_TOKEN || undefined,
});

async function init() {
  await db.executeMultiple(`
    CREATE TABLE IF NOT EXISTS users (
      id INTEGER PRIMARY KEY AUTOINCREMENT,
      username TEXT UNIQUE NOT NULL COLLATE NOCASE,
      pass_hash TEXT NOT NULL,
      salt TEXT NOT NULL,
      hwid TEXT,
      hwid_reset_count INTEGER DEFAULT 0,
      banned INTEGER DEFAULT 0,
      created_at TEXT DEFAULT (datetime('now')),
      last_login TEXT
    );
    CREATE TABLE IF NOT EXISTS tokens (
      token TEXT PRIMARY KEY,
      user_id INTEGER NOT NULL,
      hwid TEXT NOT NULL,
      expires_at TEXT NOT NULL,
      created_at TEXT DEFAULT (datetime('now'))
    );
  `);
}

function hash(password, salt) {
  return crypto.scryptSync(password, salt, 64).toString('hex');
}

function newToken() {
  return crypto.randomBytes(48).toString('hex');
}

function expires() {
  const d = new Date();
  d.setDate(d.getDate() + TOKEN_DAYS);
  return d.toISOString();
}

function adminOnly(req, res, next) {
  if (req.headers['x-admin-key'] !== ADMIN_KEY) return res.status(403).json({ error: 'forbidden' });
  next();
}

app.get('/', (req, res) => res.json({ status: 'ok' }));

app.post('/auth/login', async (req, res) => {
  try {
    const { username, password, hwid } = req.body;
    if (!username || !password || !hwid) return res.status(400).json({ error: 'username, password and hwid required' });

    const r = await db.execute({ sql: 'SELECT * FROM users WHERE username = ?', args: [username] });
    const user = r.rows[0];
    if (!user) return res.status(401).json({ error: 'invalid credentials' });
    if (user.banned) return res.status(403).json({ error: 'account banned' });
    if (hash(password, user.salt) !== user.pass_hash) return res.status(401).json({ error: 'invalid credentials' });

    if (!user.hwid) {
      await db.execute({ sql: 'UPDATE users SET hwid = ?, last_login = datetime("now") WHERE id = ?', args: [hwid, user.id] });
    } else if (user.hwid !== hwid) {
      return res.status(403).json({ error: 'hwid mismatch', detail: 'This account is bound to another machine. Contact support to reset.' });
    } else {
      await db.execute({ sql: 'UPDATE users SET last_login = datetime("now") WHERE id = ?', args: [user.id] });
    }

    await db.execute({ sql: 'DELETE FROM tokens WHERE user_id = ? AND expires_at < datetime("now")', args: [user.id] });

    const token = newToken();
    await db.execute({ sql: 'INSERT INTO tokens (token, user_id, hwid, expires_at) VALUES (?, ?, ?, ?)', args: [token, user.id, hwid, expires()] });

    res.json({ token, username: user.username, expires_in_days: TOKEN_DAYS });
  } catch (e) { console.error('login error:', e.message, e.stack); res.status(500).json({ error: 'server error', detail: e.message }); }
});

app.post('/auth/validate', async (req, res) => {
  try {
    const { token, hwid } = req.body;
    if (!token || !hwid) return res.status(400).json({ error: 'token and hwid required' });

    const r = await db.execute({
      sql: 'SELECT t.*, u.username, u.banned FROM tokens t JOIN users u ON u.id = t.user_id WHERE t.token = ?',
      args: [token]
    });
    const row = r.rows[0];

    if (!row) return res.status(401).json({ valid: false, error: 'invalid token' });
    if (row.banned) return res.status(403).json({ valid: false, error: 'account banned' });
    if (row.hwid !== hwid) return res.status(403).json({ valid: false, error: 'hwid mismatch' });
    if (new Date(row.expires_at) < new Date()) {
      await db.execute({ sql: 'DELETE FROM tokens WHERE token = ?', args: [token] });
      return res.status(401).json({ valid: false, error: 'token expired' });
    }

    res.json({ valid: true, username: row.username });
  } catch (e) { console.error(e); res.status(500).json({ error: 'server error' }); }
});

app.post('/auth/logout', async (req, res) => {
  try {
    const { token } = req.body;
    if (token) await db.execute({ sql: 'DELETE FROM tokens WHERE token = ?', args: [token] });
    res.json({ ok: true });
  } catch (e) { res.status(500).json({ error: 'server error' }); }
});

app.post('/admin/create-user', adminOnly, async (req, res) => {
  try {
    const { username, password } = req.body;
    if (!username || !password) return res.status(400).json({ error: 'username and password required' });
    if (username.length < 3 || username.length > 32) return res.status(400).json({ error: 'username must be 3-32 characters' });
    if (password.length < 6) return res.status(400).json({ error: 'password must be at least 6 characters' });

    const salt = crypto.randomBytes(16).toString('hex');
    const pass_hash = hash(password, salt);
    const r = await db.execute({ sql: 'INSERT INTO users (username, pass_hash, salt) VALUES (?, ?, ?)', args: [username, pass_hash, salt] });
    res.json({ id: Number(r.lastInsertRowid), username });
  } catch (e) {
    if (e.message && e.message.includes('UNIQUE')) return res.status(409).json({ error: 'username taken' });
    console.error(e); res.status(500).json({ error: 'server error' });
  }
});

app.post('/admin/reset-hwid', adminOnly, async (req, res) => {
  try {
    const { username } = req.body;
    if (!username) return res.status(400).json({ error: 'username required' });
    const r = await db.execute({ sql: 'UPDATE users SET hwid = NULL, hwid_reset_count = hwid_reset_count + 1 WHERE username = ?', args: [username] });
    if (r.rowsAffected === 0) return res.status(404).json({ error: 'user not found' });
    await db.execute({ sql: 'DELETE FROM tokens WHERE user_id = (SELECT id FROM users WHERE username = ?)', args: [username] });
    res.json({ ok: true });
  } catch (e) { console.error(e); res.status(500).json({ error: 'server error' }); }
});

app.post('/admin/ban', adminOnly, async (req, res) => {
  try {
    const { username, banned } = req.body;
    if (!username) return res.status(400).json({ error: 'username required' });
    const ban = banned === false ? 0 : 1;
    const r = await db.execute({ sql: 'UPDATE users SET banned = ? WHERE username = ?', args: [ban, username] });
    if (r.rowsAffected === 0) return res.status(404).json({ error: 'user not found' });
    if (ban) await db.execute({ sql: 'DELETE FROM tokens WHERE user_id = (SELECT id FROM users WHERE username = ?)', args: [username] });
    res.json({ ok: true, banned: !!ban });
  } catch (e) { console.error(e); res.status(500).json({ error: 'server error' }); }
});

app.get('/admin/users', adminOnly, async (req, res) => {
  try {
    const r = await db.execute('SELECT id, username, hwid, hwid_reset_count, banned, created_at, last_login FROM users ORDER BY id');
    res.json(r.rows);
  } catch (e) { console.error(e); res.status(500).json({ error: 'server error' }); }
});

app.delete('/admin/user/:username', adminOnly, async (req, res) => {
  try {
    const r = await db.execute({ sql: 'DELETE FROM users WHERE username = ?', args: [req.params.username] });
    if (r.rowsAffected === 0) return res.status(404).json({ error: 'user not found' });
    res.json({ ok: true });
  } catch (e) { console.error(e); res.status(500).json({ error: 'server error' }); }
});

app.post('/admin/change-password', adminOnly, async (req, res) => {
  try {
    const { username, password } = req.body;
    if (!username || !password) return res.status(400).json({ error: 'username and password required' });
    if (password.length < 6) return res.status(400).json({ error: 'password must be at least 6 characters' });
    const salt = crypto.randomBytes(16).toString('hex');
    const pass_hash = hash(password, salt);
    const r = await db.execute({ sql: 'UPDATE users SET pass_hash = ?, salt = ? WHERE username = ?', args: [pass_hash, salt, username] });
    if (r.rowsAffected === 0) return res.status(404).json({ error: 'user not found' });
    await db.execute({ sql: 'DELETE FROM tokens WHERE user_id = (SELECT id FROM users WHERE username = ?)', args: [username] });
    res.json({ ok: true });
  } catch (e) { console.error(e); res.status(500).json({ error: 'server error' }); }
});

init().then(() => {
  app.listen(PORT, () => {
    console.log(`Sovereign auth on port ${PORT}`);
  });
}).catch(e => { console.error('DB init failed:', e); process.exit(1); });
