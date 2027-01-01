<script setup lang="ts">
import { ref, watch } from 'vue'
import LedgerLayout from '../LedgerLayout.vue'
import FamilyInvites from '../FamilyInvites.vue'
import BudgetPanel from '../BudgetPanel.vue'
import { useSession } from '../stores/session'
import { api, errorText } from '../api/client'

interface Family {
  family:{ name:string }
  members:{ id:string; name:string; role:string }[]
  role:string
}
interface Summary { incomeCents:number; expenseCents:number; balanceCents:number }
interface Entry {
  id:string; ownerId:string; description:string; date:string
  direction:string; amountCents:number
}
const shared=ref<HTMLElement>()
const session = useSession()
session.scope = 'family'
const data = ref<{ home:Family; summary:Summary; rows:Entry[] }>()
const error = ref('')
const joined = ref(false)
const fmt = new Intl.NumberFormat('zh-CN',{style:'currency',currency:'CNY'})
const money = (value:number)=>fmt.format(value/100)
let revision = 0
async function load(){
  const id = ++revision
  data.value = undefined
  error.value = ''
  const params = {month:session.month,scope:'family'}
  if(!params.month || params.month<'1900-01'||params.month>'2099-12'){
    error.value='请选择有效月份。'
    return
  }
  try {
    const [home,summary,entries] = await Promise.all([
      api.get<Family>('/family'),
      api.get<Summary>('/reports/summary',{params}),
      api.get<{rows:Entry[]}>('/transactions',{params})
    ])
    if(id===revision) data.value={home:home.data,summary:summary.data,rows:entries.data.rows}
  } catch(e) { if(id===revision) error.value=errorText(e) }
}
watch(()=>session.month,load,{immediate:true})
</script>

<template>
  <LedgerLayout title="家庭协作" fixed-scope>
    <p v-if="error" role="alert">{{ error }} <button @click="load">重试</button></p>
    <p v-else-if="!data" role="status">正在读取家庭账本…</p>
    <template v-else>
      <p v-if="joined" class="success joined" role="status">已加入 {{ data.home.family.name }}，个人账本已保留。</p>
      <section class="family">
        <article>
          <div class="line members-heading">
            <h2>{{ data.home.family.name }} <span>· {{ data.home.members.length }} 人</span></h2>
            <button type="button" @click="load">刷新成员</button>
          </div>
          <div class="member" v-for="m in data.home.members" :key="m.id">
            <span class="avatar" aria-hidden="true">{{ Array.from(m.name)[0] }}</span>
            <strong>{{ m.name }}{{ m.id===session.user?.id?'（我）':'' }}</strong>
            <small>{{ m.role==='admin'?'管理员':'普通成员' }}</small>
          </div>
          <FamilyInvites v-if="data.home.role==='admin'" :solo="data.home.members.length===1" @joined="joined=true; load()"/>
        </article>
        <article>
          <h2>本月共享收支</h2>
          <div class="totals">
            <div>收入<b>{{ money(data.summary.incomeCents) }}</b></div>
            <div>支出<b>{{ money(data.summary.expenseCents) }}</b></div>
            <div>结余<b>{{ money(data.summary.balanceCents) }}</b></div>
          </div>
          <p>仅统计成员明确共享的交易，私有记录不计入家庭账本。</p>
        </article>
      </section>
      <div class="line heading">
        <h2>家庭预算</h2>
        <button @click="shared?.scrollIntoView()">查看共享明细 ↓</button>
        <small>{{ data.home.role==='admin'?'你可以调整家庭额度和预警线':'仅管理员可修改家庭预算' }}</small>
      </div>
      <BudgetPanel :key="session.month" :month="session.month" scope="family" :readonly="data.home.role!=='admin'"/>
      <article ref="shared" class="shared">
        <div class="line"><h2>共享交易 · {{ data.rows.length }} 笔</h2><RouterLink to="/transactions">查看交易记录 →</RouterLink></div>
        <p v-if="!data.rows.length">本月暂无共享交易</p>
        <div v-for="r in data.rows" :key="r.id" class="entry">
          <small>{{ r.date.slice(5) }}</small>
          <span>{{ r.description }}<small>{{ data.home.members.find(m=>m.id===r.ownerId)?.name ?? '家庭成员' }} 分享</small></span>
          <strong>{{ r.direction==='income'?'+':'−' }}{{ money(r.amountCents) }}</strong>
        </div>
      </article>
    </template>
  </LedgerLayout>
</template>

<style scoped>
.family{display:grid;grid-template-columns:minmax(0,2fr) minmax(0,3fr);gap:20px;align-items:start}
.members-heading{flex-wrap:wrap}
.members-heading span{white-space:nowrap}
.member strong{min-width:0}
.member small,.avatar{flex:none}
.joined{margin-bottom:12px}
.member,.totals{display:flex;align-items:center;gap:12px;margin-top:16px}
.member small{margin-left:auto}
.avatar{display:grid;place-items:center;background:#daf1e3;color:#16563f;border-radius:50%;width:34px;height:34px}
.totals{flex-wrap:wrap;justify-content:space-between;color:#587066}
.totals b{display:block;font-size:21px;color:#173a31}
.heading{margin:30px 0 16px;flex-wrap:wrap}
.shared{margin-top:20px}
.shared .line{flex-wrap:wrap;margin-bottom:16px}
.entry span small{display:block}
a{color:#126749}
@media(max-width:840px){.family{grid-template-columns:1fr}.entry{gap:9px}}

.member{padding:8px 12px;background:#f5f8f6;border-radius:10px;margin-top:10px}
.member small{color:#225c48}
.shared{scroll-margin-top:18px}

</style>
