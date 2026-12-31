<script setup lang="ts">
import { onMounted, onUnmounted, ref } from 'vue'
import { api, errorText } from './api/client'
import { useSession } from './stores/session'

defineProps<{ solo: boolean }>()
const emit = defineEmits<{ joined: [] }>()
interface Invitation { id: string; code: string; expiresUtc: string }
const session = useSession()
const active = ref<Invitation>()
const pending = ref(false), ready = ref(false)
const message = ref(''), error = ref(''), code = ref('')
const codeField = ref<HTMLInputElement>()
const endpoint = '/family/invitations'
const expiry = new Intl.DateTimeFormat('zh-CN', {month:'long',day:'numeric',hour:'2-digit',minute:'2-digit'})
let timer: number | undefined

function display(invite?: Invitation) {
  window.clearTimeout(timer)
  active.value = invite
  if (invite) {
    timer = window.setTimeout(() => {
      active.value = undefined
      message.value = '邀请码已过期，可以重新生成。'
    }, Math.max(0, Date.parse(invite.expiresUtc) - Date.now()))
  }
}
async function perform(action: () => Promise<void>) {
  if (pending.value) return
  pending.value = true
  message.value = error.value = ''
  try { await action() }
  catch (e) { error.value = errorText(e) }
  finally { pending.value = false }
}
function load() {
  return perform(async () => {
    const { data } = await api.get<Invitation[]>(endpoint)
    display(data[0])
    ready.value = true
  })
}
function generate() {
  return perform(async () => {
    const { data } = await api.post<Invitation>(endpoint)
    display(data)
    message.value = '邀请码已生成，只发给要邀请的家人。'
  })
}
function revoke() {
  return perform(async () => {
    if (!active.value) return
    await api.delete(endpoint + '/' + active.value.id)
    display()
    message.value = '邀请码已撤销。'
  })
}
async function copy() {
  if (!active.value) return
  error.value = ''
  try {
    await navigator.clipboard.writeText(active.value.code)
    message.value = '邀请码已复制。'
  } catch {
    codeField.value?.select()
    message.value = '已选中邀请码，请手动复制。'
  }
}
function join() {
  return perform(async () => {
    if (!code.value.trim()) { error.value = '请填写邀请码。'; return }
    await session.join(code.value.trim())
    emit('joined')
  })
}
onMounted(load)
onUnmounted(() => window.clearTimeout(timer))
</script>

<template>
  <section class="invites">
    <h3>邀请家人</h3>
    <p>家人可以在注册时填写邀请码，或登录后在家庭协作页加入。每个码仅可使用一次，24 小时内有效。</p>
    <template v-if="active">
      <div class="buttons">
        <input ref="codeField" class="ticket" aria-label="当前邀请码" :value="active.code" readonly @click="codeField?.select()">
        <button class="primary" type="button" :disabled="pending" @click="copy">复制邀请码</button>
      </div>
      <div class="buttons">
        <small>{{ expiry.format(new Date(active.expiresUtc)) }} 到期</small>
        <button type="button" :disabled="pending" @click="revoke">撤销邀请码</button>
      </div>
    </template>
    <button v-else-if="ready" class="primary" type="button" :disabled="pending" @click="generate">生成邀请码</button>
    <button v-else-if="!pending" type="button" @click="load">重新获取邀请码</button>
    <small v-if="pending" role="status">处理中…</small>
    <details v-if="solo">
      <summary>已有邀请码？加入其他家庭</summary>
      <form @submit.prevent="join">
        <p>仅限没有共享交易和家庭预算的单人家庭。加入后，当前空家庭和旧邀请码将失效，你将以普通成员身份加入，个人交易和个人预算都会保留。</p>
        <label>家庭邀请码<input required v-model.trim="code" minlength="8" maxlength="8" autocapitalize="characters"
                             autocomplete="off" placeholder="输入 8 位邀请码"></label>
        <button class="primary" :disabled="pending">确认加入其他家庭</button>
      </form>
    </details>
    <p v-if="error" role="alert">{{ error }}</p>
    <p v-else-if="message" role="status" class="success">{{ message }}</p>
  </section>
</template>

<style scoped>
.invites{margin-top:20px;padding-top:16px;border-top:1px solid #deebe3;display:grid;gap:12px}
h3,p,details{margin:0}
h3{font-size:16px}
.buttons{display:flex;align-items:center;gap:10px;flex-wrap:wrap;justify-content:space-between}
.ticket{flex:1 1 145px;width:100%;font:700 20px/1.3 ui-monospace,monospace;letter-spacing:.12em;text-align:center;padding:9px 6px;color:#10543b;border:1px dashed #7db698;background:#f0f8f3;border-radius:8px}
button.primary{padding:10px 14px;color:white;border-radius:8px;background:#126749;font-weight:550}
button.primary:hover{background:#10563f;text-decoration:none}
button:disabled{opacity:.6}
summary{font-weight:550;color:#126749;margin-bottom:0}
form{gap:12px;margin-top:12px}
label input{text-transform:uppercase;font-size:16px}
</style>
