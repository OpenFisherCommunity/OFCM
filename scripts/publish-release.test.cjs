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
  const interopBytes = Buffer.from('reviewed ZIP')
  const interop = { schema: 1, gameVersion: '4.0.25034', sourceAsset: 'OFCM-Interop-4.0.25034-win-x64.zip',
    sourceTag: 'interop-4.0.25034', bytes: interopBytes.length, sha256: checksum(interopBytes) }
  const bundle = 'ofcm-interop-win-x64-' + interop.gameVersion + '.zip'
  const source = { id: 17, name: interop.sourceAsset, size: interop.bytes, digest: 'sha256:' + interop.sha256, state: 'uploaded' }
  const sums = names.map(name => {
    const contents = name === 'ofcm-compatibility.json' ? JSON.stringify({ gameVersion: interop.gameVersion }) : name
    fs.writeFileSync(path.join(folder, name), contents)
    return checksum(contents) + '  ' + name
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
  const sourceRelease = { id: 9, prerelease: false, draft: false, tag_name: interop.sourceTag,
    assets: [source] }
  const assets = [], removedTags = []
  const repos = {
    getCommit: () => ({ data: { sha: context.sha } }),
    listReleases: () => [...releases, sourceRelease],
    createRelease: options => {
      const data = { ...options, id: 5 }
      releases.push(data)
      return { data }
    },
    getRelease: opts => ({ data: releases.find(r => r.id === opts.release_id) }),
    listReleaseAssets: opts => opts.release_id === sourceRelease.id ? [source] : assets.slice(),
    getReleaseAsset: opts => {
      const sums = assets.find(a => a.id === opts.asset_id && a.name === 'SHA256SUMS.txt')
      if (sums) return { data: sums.data }
      assert.equal(opts.asset_id, source.id)
      assert.equal(opts.headers.accept, 'application/octet-stream')
      return { data: Uint8Array.from(interopBytes).buffer }
    },
    uploadReleaseAsset: ({ name, data, headers }) => {
      assert.equal(headers['content-type'], name.endsWith('.json') ? 'application/json' :
        name.endsWith('.zip') ? 'application/zip' : 'text/plain')
      assets.push({ id: 100 + assets.length, name, size: data.length, digest: 'sha256:' + checksum(data), state: 'uploaded', data })
    },
    updateRelease: opts => {
      assert.equal(assets.length, 7)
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
  const run = () => publish({ github, context, folder, interop, core: { info() {} } })
  return { context, releases, sourceRelease, removedTags, repos, assets, run, folder, github, interop, source, bundle }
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
  assert.equal(f.assets.length, 7)
  assert.equal(f.assets.find(a => a.name === f.bundle).digest, f.source.digest)
  assert.ok(f.assets.find(a => a.name === 'SHA256SUMS.txt').data.toString().includes(f.interop.sha256 + '  ' + f.bundle))
  assert.ok(f.releases.at(-1).body.includes(f.bundle))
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
  assert.equal(f.assets.find(a => a.name === f.bundle).digest, f.source.digest)
  assert.ok(f.releases.at(-1).body.includes(f.interop.sourceTag))
  await f.run()
  assert.equal(f.assets.length, 7)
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
  f.repos.listReleaseAssets = opts => opts.release_id === f.sourceRelease.id ? [f.source] : []
  await assert.rejects(f.run(), /Remote asset verification/)
  assert.equal(f.releases.length, 5)
  assert.equal(f.releases.at(-1).draft, true)
  assert.deepEqual(f.removedTags, [])
})

for (const [reason, change, error] of [
  ['missing source', f => { f.sourceRelease.tag_name = 'other' }, /fixed interop resource/],
  ['draft', f => { f.sourceRelease.draft = true }, /Missing fixed/],
  ['prerelease', f => { f.sourceRelease.prerelease = true }, /Missing fixed/],
  ['incorrect file name', f => { f.source.name = f.bundle }, /Fixed interop/],
  ['wrong release tag', f => { f.interop.sourceTag = 'interop-4.0.25035' }, /contract/],
  ['source too large', f => { f.interop.bytes = 268435457 }, /contract/],
  ['wrong game', f => { f.interop.gameVersion = '4.0.25035' }, /contract/],
  ['changed digest', f => { f.source.digest = 'sha256:' + '0'.repeat(64) }, /Fixed interop/],
  ['changed download', f => { f.repos.getReleaseAsset = () => ({ data: Buffer.from('fixed BAD') }) }, /content mismatch/],
  ['extra files', f => { f.repos.listReleaseAssets = () => [f.source, { name: 'unreviewed' }] }, /Fixed interop/]
]) {
  test('interop validation preserves the current preview on ' + reason, async t => {
    const f = fixture(t)
    change(f)
    await assert.rejects(f.run(), error)
    assert.equal(f.releases.length, 4)
    assert.equal(f.assets.length, 0)
    assert.deepEqual(f.removedTags, [])
  })
}

test('same published preview cannot adopt a different interop', async t => {
  const f = fixture(t)
  await f.run()
  f.assets.find(a => a.name === f.bundle).digest = 'sha256:' + '1'.repeat(64)
  await assert.rejects(f.run(), /Published interop differs/)
  assert.equal(f.assets.length, 7)
})

test('published checksums catch changed code without replacing the public asset', async t => {
  const f = fixture(t)
  await f.run()
  f.assets.find(a => a.name === 'OFCM-Server-win-x64.zip').digest = 'sha256:' + '0'.repeat(64)
  await assert.rejects(f.run(), /Published checksums/)
  assert.equal(f.assets.length, 7)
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
