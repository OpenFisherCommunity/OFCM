'use strict'
const fs = require('node:fs')
const path = require('node:path')
const { createHash } = require('node:crypto')

const distributions = ['OFCM-Client-win-x64.zip', 'OFCM-Sdk-win-x64.zip', 'OFCM-ServerOverlay.zip',
  'OFCM-Server-win-x64.zip', 'ofcm-compatibility.json']
const sums = 'SHA256SUMS.txt'
const previewTag = /^preview-[0-9a-f]{12}$/
const digest = bytes => createHash('sha256').update(bytes).digest('hex')

function artifacts(folder) {
  const files = [...distributions, sums].map(name => {
    const bytes = fs.readFileSync(path.join(folder, name))
    if (!bytes.length) throw Error('Empty release file: ' + name)
    return { name, bytes, digest: 'sha256:' + digest(bytes) }
  })
  const lines = files.at(-1).bytes.toString('ascii').trim().split(/\r?\n/)
  if (lines.length !== distributions.length ||
      files.slice(0, -1).some(f => !lines.includes(f.digest.slice(7) + '  ' + f.name)))
    throw Error('Release checksums differ from the build output')
  return files
}

function channel(ref, sha) {
  if (ref === 'refs/heads/main') return { preview: true, tag: 'preview-' + sha.slice(0, 12) }
  if (!/^refs\/tags\/v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/.test(ref))
    throw Error('Expected main or a stable vMAJOR.MINOR.PATCH tag')
  return { preview: false, tag: ref.slice(10) }
}

async function publish({ github, context, core, folder = 'artifacts/release' }) {
  const { repo, sha, ref } = context
  const { preview, tag } = channel(ref, sha)
  const api = github.rest.repos
  const list = () => github.paginate(api.listReleases, { ...repo, per_page: 100 })
  const isHead = async () => (await api.getCommit({ ...repo, ref: 'main' })).data.sha === sha
  if (preview && !await isHead()) return core.info('Skipped superseded main commit')
  const files = artifacts(folder)
  const marker = '<!-- ofcm:' + sha + ' -->'
  const base = 'https://github.com/' + repo.owner + '/' + repo.repo + '/blob/' + sha
  const body = [
    preview ? '自动预览版，供离线测试。' : 'OFCM 正式版。仅用于单机模拟器或离线环境。',
    '- 玩家下载 **OFCM-Client-win-x64.zip**。[安装说明](' + base + '/docs/INSTALL.md) · 需自备匹配的游戏副本和本地 interop。',
    '- 作者下载 **OFCM-Sdk-win-x64.zip**。[开发指南](' + base + '/docs/SDK.md) · 托管工程使用 .NET 10 SDK。',
    '- 服主在 RF4 Hub 选择增强版，由 Hub 安装 **OFCM-Server-win-x64.zip** 和匹配的服务端资源。无需安装 Go 或 Git。',
    '- 开发者可下载 **OFCM-ServerOverlay.zip**。[部署说明](' + base + '/docs/SERVER_OVERLAY.md) · 需要匹配的上游源码。',
    '使用 SHA256SUMS.txt 核对四个 ZIP 和 ofcm-compatibility.json。构建提交 ' + sha, marker
  ].join('\n\n')

  let release = (await list()).find(r => r.tag_name === tag)
  if (release && (release.prerelease !== preview || (release.draft && !release.body?.includes(marker))))
    throw Error('Refusing to modify an unrelated release or draft: ' + tag)

  if (!release) {
    release = (await api.createRelease({
      ...repo, tag_name: tag, target_commitish: sha, name: 'OFCM ' + tag, body,
      draft: true, prerelease: preview
    })).data
  }
  const id = { ...repo, release_id: release.id }
  const assets = async () => github.paginate(api.listReleaseAssets, { ...id, per_page: 100 })
  const existing = await assets()
  const complete = files.every(f => existing.some(a => a.name === f.name && a.state === 'uploaded' && a.size > 0))
  if (!release.draft && complete) {
    core.info('Keeping existing published assets for ' + tag)
  } else {
    // Never replace a published file. A retry may refresh this commit's unfinished draft.
    for (const file of files) {
      const old = existing.find(a => a.name === file.name)
      if (old?.state === 'uploaded' && old.digest === file.digest) continue
      if (old) {
        if (!release.draft) throw Error('Published asset already exists: ' + file.name)
        await api.deleteReleaseAsset({ ...repo, asset_id: old.id })
      }
      await api.uploadReleaseAsset({
        ...id, name: file.name, data: file.bytes,
        headers: { 'content-type': file.name === sums ? 'text/plain' :
          file.name.endsWith('.json') ? 'application/json' : 'application/zip' }
      })
    }
    const uploaded = await assets()
    for (const file of files) {
      const asset = uploaded.find(a => a.name === file.name)
      if (asset?.state !== 'uploaded' || asset.size !== file.bytes.length || asset.digest !== file.digest)
        throw Error('Remote asset verification failed: ' + file.name)
    }
    if (release.draft) {
      if (preview && !await isHead()) {
        await api.deleteRelease(id)
        return core.info('Discarded superseded draft')
      }
      release = (await api.updateRelease({
        ...id, draft: false, prerelease: preview, make_latest: preview ? 'false' : 'true'
      })).data
    }
  }
  core.info('Published ' + release.html_url)
  if (!preview || release.draft || !release.prerelease) return
  await retainLatestPreview(github, repo, release.id)
}

async function retainLatestPreview(github, repo, publishedId) {
  const api = github.rest.repos
  const releases = await github.paginate(api.listReleases, { ...repo, per_page: 100 })
  const previews = releases.filter(r => r.prerelease && !r.draft)
  if (!previews.some(r => r.id === publishedId))
    throw Error('Published preview not found, skipping cleanup')
  // Delayed webhooks and retries must not displace a newer publication.
  previews.sort((a, b) => Date.parse(b.published_at) - Date.parse(a.published_at) || b.id - a.id)
  for (const old of previews.slice(1)) {
    // Recheck in case a maintainer promoted a preview while the build was running.
    const current = (await api.getRelease({ ...repo, release_id: old.id })).data
    if (current.draft || !current.prerelease || current.tag_name !== old.tag_name) continue
    await api.deleteRelease({ ...repo, release_id: old.id })
    if (previewTag.test(old.tag_name) && old.body?.includes('<!-- ofcm:')) {
      try {
        await github.rest.git.deleteRef({ ...repo, ref: 'tags/' + old.tag_name })
      } catch (e) {
        if (e.status !== 404 && e.status !== 422) throw e
      }
    }
  }
}

module.exports = { publish, channel, artifacts, retainLatestPreview }
