'use strict'
// 本地只读。DSH v4 的每次追加都可能是独立的 Zstandard 帧。
// 按 RFC 8878 解析边界，不在压缩内容里搜索魔数。解压工作交给 DSH 自带的 Node.js。
const {zstdDecompressSync} = require('node:zlib')
const {TextDecoder} = require('node:util')
let decoder
const limit = 64 * 1024 * 1024
function frameEnd(b, pos) {
  if (b.length - pos < 5) return 0
  if (b.readUInt32LE(pos) !== 0xfd2fb528) throw Error()
  const f = b[pos + 4], single = (f & 32) !== 0
  if (f & 8) throw Error()
  pos += 5 + (single ? 0 : 1) + [0,1,2,4][f & 3] + [single ? 1 : 0,2,4,8][f >> 6]
  for (;;) {
    if (pos + 3 > b.length) return 0
    const block = b.readUIntLE(pos, 3), kind = (block >> 1) & 3
    if (kind === 3) throw Error()
    pos += 3 + (kind === 1 ? 1 : block >>> 3)
    if (block & 1) break
  }
  if (f & 4) pos += 4
  return pos <= b.length ? pos : 0
}
let summary, current, tail = ''
function event(line) {
  const o = JSON.parse(line), d = o.data
  if (!summary) {
    if (o.type !== 'session' || o.version !== 4 || !o.id || !o.cwd ||
        typeof o.delegationDepth !== 'number') throw Error()
    summary = {Id:o.id, Cwd:o.cwd, Child:o.delegationDepth !== 0 || !!o.isSeeded, Turns:[]}
    return
  }
  if (o.type === 'session') throw Error()
  if (summary.Child) return
  if (o.type === 'session/title' && typeof d.title === 'string' && d.title.trim())
    summary.Title = d.title.trim().slice(0,1024)
  if (o.type === 'turn/start') {
    if (!Number.isSafeInteger(d.turn) || !Number.isSafeInteger(o.time)) throw Error()
    if (current) current.State = 'aborted'
    current = {Id:String(d.turn), Start:o.time, User:false, State:'open'}
    summary.Turns.push(current)
  }
  if (o.type === 'user/message' && current && d.source?.kind === 'user') current.User = true
  if (o.type === 'turn/end') {
    if (!current || current.Id !== String(d.turn) || !Number.isSafeInteger(o.time) ||
        !d.reason || typeof d.reason.kind !== 'string') throw Error()
    current.End = o.time
    current.State = d.reason.kind === 'completed' ? 'completed' : 'rejected'
    current = null
  }
}
function feed(buf, header) {
  const lines = (tail + decoder.decode(buf, {stream:true})).split('\n')
  tail = lines.pop()
  if (tail.length > limit) throw Error()
  for (const line of lines) if (line.trim()) {
    event(line)
    if (header) break
  }
}
async function read(input, header) {
  summary = current = undefined
  tail = ''
  decoder = new TextDecoder('utf-8', {fatal:true})
  let remaining = Buffer.alloc(0)
  for await (const chunk of input) {
    const b = remaining.length ? Buffer.concat([remaining, chunk]) : chunk
    let pos = 0
    while (pos < b.length) {
      const end = frameEnd(b, pos)
      if (!end) break
      feed(zstdDecompressSync(b.subarray(pos,end), {maxOutputLength:limit}),header)
      if (header && summary) return summary
      pos = end
    }
    remaining = b.subarray(pos)
    if (remaining.length > limit) throw Error()
  }
  if (remaining.length || tail.trim()) throw new RangeError()
  if (decoder.decode() || !summary) throw Error()
  return summary
}
async function run() {
  if (process.argv[1] !== 'headers') return read(process.stdin, false)
  // 历史排查仅提取会话第一行的目录信息。路径列表由管理器逐项核对后经标准输入传入。
  let source = ''
  process.stdin.setEncoding('utf8')
  for await (const chunk of process.stdin) source += chunk
  const result = []
  for (const path of JSON.parse(source)) {
    try { result.push(await read(require('node:fs').createReadStream(path), true)) }
    catch { result.push(null) }
  }
  return result
}
// 只报状态，不把原始日志片段带到标准错误。
run().then(result=>process.stdout.write(JSON.stringify(result))).catch(err=>{process.exitCode=err instanceof RangeError?3:2})
