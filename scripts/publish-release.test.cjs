'use strict'
const test = require('node:test')
const assert = require('node:assert/strict')
const fs = require('node:fs')
const path = require('node:path')
const os = require('node:os')
const { createHash } = require('node:crypto')
const { channel, publish, retainLatestPreview } = require('./publish-release.cjs')

function fixture(t) {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'ofcm-release-'))
  const names = ['OFCM-Client-win-x64.zip', 'OFCM-Sdk-win-x64.zip', 'OFCM-ServerOverlay.zip',
    'OFCM-Server-win-x64.zip', 'ofcm-compatibility.json']
  const checksum = bytes => createHash('sha256').update(bytes).digest('hex')
  const sums = names.map(name => {
    fs.writeFileSync(path.join(folder, name), name)
    return checksum(name) + '  ' + name
  })
  fs.writeFileSync(path.join(folder, 'SHA256SUMS.txt'), sums.join('\r\n') + '\r\n')
  t.after(() => {
    for (const name of [...names, 'SHA256SUMS.txt']) fs.unlinkSync(path.join(folder, name))
    fs.rmdirSync(folder)
  })
  const context = { repo: { owner: 'test', repo: 'sample' }, sha: 'a'.repeat(40), ref: 'refs/heads/main' }
  const releases = [
    { id: 1, prerelease: false, tag_name: 'v1.0.0' },
    { id: 2, prerelease: true, tag_name: 'preview-123456789abc', body: '<!-- ofcm:old -->' },
    { id: 3, prerelease: true, tag_name: 'manual-beta' },
    { id: 4, prerelease: true, draft: true, tag_name: 'draft' }
  ]
  const assets = [], removedTags = []
  const repos = {
    getCommit: () => ({ data: { sha: context.sha } }),
    listReleases: () => releases.slice(),
    createRelease: options => {
      const data = { ...options, id: 5 }
      releases.push(data)
      return { data }
    },
    getRelease: opts => ({ data: releases.find(r => r.id === opts.release_id) }),
    listReleaseAssets: () => assets.slice(),
    uploadReleaseAsset: ({ name, data, headers }) => {
      assert.equal(headers['content-type'], name.endsWith('.json') ? 'application/json' :
        name.endsWith('.zip') ? 'application/zip' : 'text/plain')
      assets.push({ name, size: data.length, digest: 'sha256:' + checksum(data), state: 'uploaded' })
    },
    updateRelease: opts => {
      assert.equal(assets.length, 6)
      return { data: Object.assign(releases.at(-1), opts) }
    },
    deleteRelease: opts => {
      assert.ok(releases.some(r => r.id !== opts.release_id && r.prerelease && !r.draft))
      const index = releases.findIndex(r => r.id === opts.release_id)
      assert.ok(index >= 0 && releases[index].prerelease && !releases[index].draft)
      releases.splice(index, 1)
    }
  }
  const github = { rest: { repos, git: { deleteRef: opts => removedTags.push(opts.ref) } },
    paginate: (fn, opts) => fn(opts) }
  const run = () => publish({ github, context, folder, core: { info() {} } })
  return { context, releases, removedTags, repos, assets, run, folder, github }
}

test('only main and stable numeric tags can publish', () => {
  for (const ref of ['refs/heads/feature', 'refs/tags/v1.0.0-rc', 'refs/tags/v1', 'refs/tags/v01.0.0'])
    assert.throws(() => channel(ref, 'abc'))
})

test('keep one verified preview and preserve stable releases, drafts and manual tags', async t => {
  const f = fixture(t)
  await f.run()
  assert.deepEqual(f.releases.map(r => r.id), [1, 4, 5])
  assert.equal(f.releases.at(-1).make_latest, 'false')
  assert.deepEqual(f.removedTags, ['tags/preview-123456789abc'])
  await f.run()
  assert.equal(f.assets.length, 6)
  assert.ok(f.assets.some(a => a.name === 'OFCM-Server-win-x64.zip'))
  assert.ok(f.assets.some(a => a.name === 'ofcm-compatibility.json'))
  assert.equal(f.releases.length, 3)
})

test('a stable tag leaves the preview channel alone', async t => {
  const f = fixture(t)
  f.context.ref = 'refs/tags/v1.2.3'
  await f.run()
  assert.equal(f.releases.length, 5)
  assert.equal(f.releases.at(-1).tag_name, 'v1.2.3')
  assert.equal(f.releases.at(-1).make_latest, 'true')
  assert.equal(f.releases.at(-1).prerelease, false)
})

test('manual previews keep the newest publication even when webhooks arrive late', async t => {
  const f = fixture(t)
  f.releases[1].published_at = '2026-01-01T00:00:00Z'
  f.releases[2].published_at = '2026-01-02T00:00:00Z'
  await retainLatestPreview(f.github, f.context.repo, 2)
  assert.deepEqual(f.releases.map(r => r.id), [1, 3, 4])
  assert.deepEqual(f.removedTags, ['tags/preview-123456789abc'])
})

test('a stale main run cannot replace a newer preview', async t => {
  const f = fixture(t)
  f.repos.getCommit = () => ({ data: { sha: 'other' } })
  await f.run()
  assert.equal(f.releases.length, 4)
  assert.equal(f.assets.length, 0)
})

test('a failed upload never removes the previous preview', async t => {
  const f = fixture(t)
  f.repos.listReleaseAssets = () => []
  await assert.rejects(f.run(), /Remote asset verification/)
  assert.equal(f.releases.length, 5)
  assert.equal(f.releases.at(-1).draft, true)
  assert.deepEqual(f.removedTags, [])
})

test('a changed build artifact blocks publication', async t => {
  const f = fixture(t)
  fs.appendFileSync(path.join(f.folder, 'OFCM-Sdk-win-x64.zip'), 'changed')
  await assert.rejects(f.run(), /checksums/)
  assert.equal(f.releases.length, 4)
})

for (const name of ['ofcm-compatibility.json', 'OFCM-Server-win-x64.zip']) {
  test('tampering blocks publication of ' + name, async t => {
    const f = fixture(t)
    fs.appendFileSync(path.join(f.folder, name), 'changed')
    await assert.rejects(f.run(), /checksums/)
    assert.equal(f.assets.length, 0)
  })
}
