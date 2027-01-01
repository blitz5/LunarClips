const express = require('express');
const crypto = require('crypto');
const Database = require('better-sqlite3');
const path = require('path');

const app = express();
app.use(express.json());

const DB_PATH = process.env.DB_PATH || path.join(__dirname, 'sovereign.db');
const PORT = process.env.PORT || 3800;
const ADMIN_KEY = process.env.ADMIN_KEY || crypto.randomBytes(32).toString('hex');
const TOKEN_DAYS = 30;

const db = new Database(DB_PATH);
db.pragma('journal_mode = WAL');
db.pragma('foreign_keys = ON');

db.exec(`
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
    user_id INTEGER NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    hwid TEXT NOT NULL,
    expires_at TEXT NOT NULL,
    created_at TEXT DEFAULT (datetime('now'))
  );
`);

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

// --- Auth endpoints ---

app.post('/auth/login', (req, res) => {
  const { username, password, hwid } = req.body;
  if (!username || !password || !hwid) return res.status(400).json({ error: 'username, password and hwid required' });

  const user = db.prepare('SELECT * FROM users WHERE username = ?').get(username);
  if (!user) return res.status(401).json({ error: 'invalid credentials' });
  if (user.banned) return res.status(403).json({ error: 'account banned' });
  if (hash(password, user.salt) !== user.pass_hash) return res.status(401).json({ error: 'invalid credentials' });

  if (!user.hwid) {
    db.prepare('UPDATE users SET hwid = ?, last_login = datetime("now") WHERE id = ?').run(hwid, user.id);
  } else if (user.hwid !== hwid) {
    return res.status(403).json({ error: 'hwid mismatch', detail: 'This account is bound to another machine. Contact support to reset.' });
  } else {
    db.prepare('UPDATE users SET last_login = datetime("now") WHERE id = ?').run(user.id);
  }

  db.prepare('DELETE FROM tokens WHERE user_id = ? AND expires_at < datetime("now")').run(user.id);

  const token = newToken();
  db.prepare('INSERT INTO tokens (token, user_id, hwid, expires_at) VALUES (?, ?, ?, ?)').run(token, user.id, hwid, expires());

  res.json({ token, username: user.username, expires_in_days: TOKEN_DAYS });
});

app.post('/auth/validate', (req, res) => {
  const { token, hwid } = req.body;
  if (!token || !hwid) return res.status(400).json({ error: 'token and hwid required' });

  const row = db.prepare(`
    SELECT t.*, u.username, u.banned FROM tokens t
    JOIN users u ON u.id = t.user_id
    WHERE t.token = ?
  `).get(token);

  if (!row) return res.status(401).json({ valid: false, error: 'invalid token' });
  if (row.banned) return res.status(403).json({ valid: false, error: 'account banned' });
  if (row.hwid !== hwid) return res.status(403).json({ valid: false, error: 'hwid mismatch' });
  if (new Date(row.expires_at) < new Date()) {
    db.prepare('DELETE FROM tokens WHERE token = ?').run(token);
    return res.status(401).json({ valid: false, error: 'token expired' });
  }

  res.json({ valid: true, username: row.username });
});

app.post('/auth/logout', (req, res) => {
  const { token } = req.body;
  if (token) db.prepare('DELETE FROM tokens WHERE token = ?').run(token);
  res.json({ ok: true });
});

// --- Admin endpoints ---

app.post('/admin/create-user', adminOnly, (req, res) => {
  const { username, password } = req.body;
  if (!username || !password) return res.status(400).json({ error: 'username and password required' });
  if (username.length < 3 || username.length > 32) return res.status(400).json({ error: 'username must be 3-32 characters' });
  if (password.length < 6) return res.status(400).json({ error: 'password must be at least 6 characters' });

  const salt = crypto.randomBytes(16).toString('hex');
  const pass_hash = hash(password, salt);
  try {
    const r = db.prepare('INSERT INTO users (username, pass_hash, salt) VALUES (?, ?, ?)').run(username, pass_hash, salt);
    res.json({ id: r.lastInsertRowid, username });
  } catch (e) {
    if (e.message.includes('UNIQUE')) return res.status(409).json({ error: 'username taken' });
    throw e;
  }
});

app.post('/admin/reset-hwid', adminOnly, (req, res) => {
  const { username } = req.body;
  if (!username) return res.status(400).json({ error: 'username required' });
  const r = db.prepare('UPDATE users SET hwid = NULL, hwid_reset_count = hwid_reset_count + 1 WHERE username = ?').run(username);
  if (r.changes === 0) return res.status(404).json({ error: 'user not found' });
  db.prepare('DELETE FROM tokens WHERE user_id = (SELECT id FROM users WHERE username = ?)').run(username);
  res.json({ ok: true });
});

app.post('/admin/ban', adminOnly, (req, res) => {
  const { username, banned } = req.body;
  if (!username) return res.status(400).json({ error: 'username required' });
  const ban = banned === false ? 0 : 1;
  const r = db.prepare('UPDATE users SET banned = ? WHERE username = ?').run(ban, username);
  if (r.changes === 0) return res.status(404).json({ error: 'user not found' });
  if (ban) db.prepare('DELETE FROM tokens WHERE user_id = (SELECT id FROM users WHERE username = ?)').run(username);
  res.json({ ok: true, banned: !!ban });
});

app.get('/admin/users', adminOnly, (req, res) => {
  const users = db.prepare('SELECT id, username, hwid, hwid_reset_count, banned, created_at, last_login FROM users ORDER BY id').all();
  res.json(users);
});

app.delete('/admin/user/:username', adminOnly, (req, res) => {
  const r = db.prepare('DELETE FROM users WHERE username = ?').run(req.params.username);
  if (r.changes === 0) return res.status(404).json({ error: 'user not found' });
  res.json({ ok: true });
});

app.post('/admin/change-password', adminOnly, (req, res) => {
  const { username, password } = req.body;
  if (!username || !password) return res.status(400).json({ error: 'username and password required' });
  if (password.length < 6) return res.status(400).json({ error: 'password must be at least 6 characters' });
  const salt = crypto.randomBytes(16).toString('hex');
  const pass_hash = hash(password, salt);
  const r = db.prepare('UPDATE users SET pass_hash = ?, salt = ? WHERE username = ?').run(pass_hash, salt, username);
  if (r.changes === 0) return res.status(404).json({ error: 'user not found' });
  db.prepare('DELETE FROM tokens WHERE user_id = (SELECT id FROM users WHERE username = ?)').run(username);
  res.json({ ok: true });
});

app.listen(PORT, () => {
  console.log(`Sovereign auth on port ${PORT}`);
  console.log(`Admin key: ${ADMIN_KEY}`);
});
