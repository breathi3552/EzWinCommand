const { execFileSync } = require('node:child_process');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');

const version = readFileSync(join(__dirname, '..', 'VERSION'), 'utf8').trim();
if (!/^(0|[1-9]\d{0,2})\.(0|[1-9]\d{0,2})\.(0|[1-9]\d{0,2})$/.test(version)) {
  throw new Error('VERSION 需为三段数字，每段范围 0–999。');
}
const [major, minor, patch] = version.split('.').map(Number);

function revision() {
  if (process.env.GITHUB_ACTIONS === 'true') return process.env.GITHUB_SHA.slice(0, 8);
  const git = (...args) => execFileSync('git', args, {
    cwd: __dirname, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'],
  }).trim();
  try {
    const sha = git('rev-parse', '--verify', 'HEAD').slice(0, 8);
    return git('status', '--porcelain') ? `${sha}.dirty` : sha;
  } catch {
    return 'unknown'; // 源码归档可能不含 Git 元数据。
  }
}

module.exports = ({ config }) => ({
  ...config,
  version,
  android: { ...config.android, versionCode: major * 1_000_000 + minor * 1_000 + patch },
  extra: { ...config.extra, revision: revision(), builtAt: new Date().toISOString() },
});
