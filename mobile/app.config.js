const { execFileSync } = require('node:child_process');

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
  extra: { ...config.extra, revision: revision(), builtAt: new Date().toISOString() },
});
