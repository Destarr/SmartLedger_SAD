<script setup lang="ts">
import { computed, nextTick, onUnmounted, ref } from 'vue'
import LedgerLayout from '../LedgerLayout.vue'
import { api, errorText } from '../api/client'
import { useSession } from '../stores/session'

interface Reply {
  status:'ok'|'degraded'|'clarify'|'unsupported'
  source:'local'|'deepseek'
  answer:string
  result:null | { month:string; scope:string; metric:'income'|'expense'|'balance'; category:string|null; amountCents:number }
}
interface Turn { question:string; reply?:Reply; error?:string }
const session=useSession()
const draft=ref('')
const turns=ref<Turn[]>([])
const busy=ref(false)
const input=ref<HTMLTextAreaElement>()
const history=ref<HTMLDivElement>()
const controller=new AbortController()
onUnmounted(()=>controller.abort())
const fmt=new Intl.NumberFormat('zh-CN',{style:'currency',currency:'CNY'})
const labels={income:'收入',expense:'支出',balance:'结余'}
const states={ok:'查询完成',degraded:'降级查询',clarify:'请补充条件',unsupported:'不支持此请求'}
const prompts=computed(()=>{
  const month=session.month || '2026-12'
  const prefix=month.slice(0,4)+'年'+Number(month.slice(5))+'月'
  return ['个人总支出','家庭餐饮支出','个人收入','家庭结余'].map(label=>({label,text:prefix+label+'是多少？'}))
})
async function scroll(){
  await nextTick()
  if(history.value)history.value.scrollTop=history.value.scrollHeight
}
async function ask(question:string){
  question=question.trim()
  if(!question || busy.value || question.length>300)return
  busy.value=true
  draft.value=''
  turns.value.push({question})
  const turn=turns.value[turns.value.length-1]
  void scroll()
  try{
    const {data}=await api.post<Reply>('/ai/chat',{question, month:session.month},{signal:controller.signal})
    turn.reply=data
  }catch(e){turn.error=errorText(e)}
  finally{
    busy.value=false
    await scroll()
    input.value?.focus({preventScroll:true})
  }
}
function edit(text:string){
  draft.value=text
  input.value?.focus()
}
function enter(e:KeyboardEvent){
  if(e.isComposing || e.shiftKey)return
  e.preventDefault()
  void ask(draft.value)
}
</script>

<template>
  <LedgerLayout title="AI 财务助手" hide-filters>
    <article>
      <div class="line">
        <h2>✧　只读账本查询</h2>
        <button v-if="turns.length" :disabled="busy" @click="turns=[]">清空对话</button>
      </div>
      <div class="history" ref="history" role="log" aria-label="财务问答">
        <div v-if="!turns.length" class="welcome-chat">
          <h2>想查哪一项收支？</h2>
          <p>一次可查单月收入、支出、结余或一类支出。结余是当月收入减支出。暂不支持预算、排名和跨月比较。金额由账本统计，家庭查询只包含共享交易。</p>
        </div>
        <section v-for="(turn,i) in turns" :key="i">
          <div class="question">{{ turn.question }}</div>
          <div class="reply" v-if="turn.reply">
            <small class="origin" :class="{model:turn.reply.source==='deepseek'}">{{ turn.reply.source==='deepseek'?'DeepSeek 解析':'本地规则' }} · {{ states[turn.reply.status] }}</small>
            <div v-if="turn.reply.result && ['ok','degraded'].includes(turn.reply.status)" class="amount">
              <strong>{{ fmt.format(turn.reply.result.amountCents/100) }}</strong>
              {{ turn.reply.result.month }} · {{ turn.reply.result.scope==='family'?'家庭共享':'个人' }} · {{ turn.reply.result.category }}{{ labels[turn.reply.result.metric] }}
            </div>
            <p>{{ turn.reply.answer }}</p>
            <button v-if="turn.reply.status==='clarify'" :disabled="busy" @click="edit(turn.question)">补充原问题</button>
          </div>
          <div v-else-if="turn.error" role="alert">{{turn.error}} <button :disabled="busy" @click="ask(turn.question)">重试</button></div>
          <p v-else role="status" class="loading">正在查询账本…</p>
        </section>
      </div>
      <div class="prompts">
        <button v-for="q in prompts" :key="q.label" :disabled="busy" :title="q.text" @click="ask(q.text)">{{q.text.split('月')[0]}}月 · {{q.label}}</button>
      </div>
      <form @submit.prevent="ask(draft)">
        <textarea ref="input" v-model="draft" aria-label="财务问题" maxlength="300" rows="2" :disabled="busy" placeholder="例如：我吃饭花了多少钱？" @keydown.enter="enter"></textarea>
        <div class="line"><small>默认查 {{ session.month }} 个人账本。写“家庭”查共享账本，写“本月”查当前自然月。{{draft.length}} / 300</small>
          <button class="send" :disabled="busy||!draft.trim()">{{busy?'查询中…':'发送 ↑'}}</button></div>
      </form>
    </article>
    <p>离开页面后清空对话。启用 DeepSeek 时，问题可能发给模型服务，请勿输入敏感信息。</p>
  </LedgerLayout>
</template>

<style scoped>
.history{height:clamp(250px,39vh,560px);overflow:auto;padding:14px 4px;margin:14px 0;border-block:1px solid #e4ece7}
.welcome-chat{max-width:460px;margin:6vh auto;text-align:center}
.question,.reply{width:fit-content;max-width:90%;padding:14px 18px;overflow-wrap:anywhere;border-radius:16px;margin:10px 0}
.question{background:#155e49;color:white;margin-left:auto;border-bottom-right-radius:3px;white-space:pre-wrap}
.reply{background:#f2f7f3;border-bottom-left-radius:3px}
.reply p{margin-top:8px}
.amount{margin:8px 0}
.amount strong{display:block;font-size:26px;color:#126749}
.prompts{display:flex;flex-wrap:wrap;gap:8px;margin-bottom:16px}
.prompts button{border:1px solid #cbded4;border-radius:18px;padding:6px 10px;font-size:13px}
form{gap:10px}
textarea{font:inherit;resize:vertical;padding:14px;border:1px solid #b4cdc2;border-radius:12px;color:inherit;min-width:0;width:100%}
.send{background:#126749;color:white;padding:9px 20px;border-radius:8px;flex-shrink:0}
button:disabled{opacity:.55;cursor:default}
@media(max-width:600px){article{padding:12px}.prompts button{font-size:12px;padding:5px 7px}.reply,.question{max-width:98%}.line small{font-size:12px}}

.origin{display:inline-block;padding:3px 9px;border-radius:7px;background:#e1ebe6;color:#36594e;font-size:12px}
.origin.model{background:#d6f3df;color:#11573c}
.amount{padding:10px 14px;background:white;border-radius:10px;font-size:14px}
.reply{border:1px solid #dfebe4}
.history{height:clamp(230px,calc(100dvh - 500px),530px)}
@media(max-width:740px){
 .history{height:clamp(210px,calc(100dvh - 610px),380px)}
 .welcome-chat{margin:14px auto}
 .reply{padding:10px}
 .prompts{gap:5px}
 .amount{padding:6px 10px}
}

</style>
