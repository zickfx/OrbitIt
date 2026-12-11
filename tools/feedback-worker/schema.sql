-- OrbitIt anonymous usage count (POST /v1/ping). One row per install (random id) and daily totals.
CREATE TABLE IF NOT EXISTS installs (
  id TEXT PRIMARY KEY, first INTEGER NOT NULL, last INTEGER NOT NULL,
  version TEXT, channel TEXT, ae TEXT, os TEXT, language TEXT,
  opens INTEGER DEFAULT 0, runs INTEGER DEFAULT 0, errors INTEGER DEFAULT 0
);
CREATE TABLE IF NOT EXISTS daily (
  day TEXT NOT NULL, version TEXT NOT NULL, ae TEXT NOT NULL,
  pings INTEGER DEFAULT 0, opens INTEGER DEFAULT 0, runs INTEGER DEFAULT 0, errors INTEGER DEFAULT 0,
  PRIMARY KEY (day, version, ae)
);
CREATE INDEX IF NOT EXISTS installs_last ON installs (last);
