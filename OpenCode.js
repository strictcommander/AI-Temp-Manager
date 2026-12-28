// OpenCode 2 本地插件。仅发送已交付的用户消息编号、登记回执与完成状态。
import {Plugin} from '@opencode/plugin'
import {spawnSync} from 'node:child_process'
const exe = __ALPHA_EXE__
const types = ['session.inbox.enqueued','session.inbox.cancelled','session.inbox.delivered',
    'session.execution.succeeded','session.execution.failed','session.execution.interrupted','session.tool.success']
function notify(session_id, turn_id, hook_event_name, extra = {}) {
  const result = spawnSync(exe, ['hook','--harness','opencode'], {
    input: JSON.stringify({session_id,turn_id,hook_event_name,...extra}),
    windowsHide: true, timeout: 15000, shell: false, encoding: 'utf8'
  })
  if (result.error || result.status !== 0) throw new Error('规范Alpha 未能保存本次 OpenCode 事件')
}
async function observe(ctx, signal) {
  const queued = new Map(), active = new Map()
  for await (const event of ctx.event.subscribe({types,signal})) {
    const d = event.data, id = d.sessionID
    if (event.type === 'session.inbox.enqueued') {
      if (d.item.type === 'user') queued.set(d.inboxID,id)
    } else if (event.type === 'session.inbox.cancelled') {
      queued.delete(d.inboxID)
    } else if (event.type === 'session.inbox.delivered' && queued.get(d.inboxID) === id) {
      queued.delete(d.inboxID)
      if (active.has(id)) continue
      const session = await ctx.session.get({sessionID:id})
      if (session.parentID) continue
      const cwd = event.location?.directory ?? session.location?.directory
      notify(id,d.inboxID,'chat.message',{cwd})
      active.set(id,d.inboxID)
    } else if (active.has(id)) {
      const turn = active.get(id)
      if (event.type === 'session.tool.success') {
        const output = d.content.filter(c=>c.type === 'text').map(c=>c.text)
          .flatMap(t=>t.split(/\r?\n/)).filter(line=>/^\s*AlphaReceipt=[0-9a-f-]{36}\s*$/i.test(line))
        if (output.length) notify(id,turn,'tool.execute.after',{output:output.join('\n')})
      } else if (event.type.startsWith('session.execution.')) {
        if (event.type === 'session.execution.succeeded') notify(id,turn,'session.idle',{status:'stop'})
        else notify(id,turn,'session.error')
        active.delete(id)
      }
    }
  }
}
export default Plugin.define({
  id: 'alpha-temp',
  setup(ctx) {
    const controller = new AbortController()
    const watching = observe(ctx,controller.signal).catch(err=>{
      if (!controller.signal.aborted) console.error('规范Alpha 停止接收轮次事件，请检查本机配置。', err.name)
    })
    return async ()=>{controller.abort();await watching}
  }
})
