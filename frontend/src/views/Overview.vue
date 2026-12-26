<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { api, errorText } from '../api/client'
import { useSession } from '../stores/session'
import Brand from '../Brand.vue'
import Landscape from '../Landscape.vue'

interface Summary {
  incomeCents:number; expenseCents:number; balanceCents:number
  categoryBreakdown:{name:string; amountCents:number}[]
}
interface Budget { limitCents:number|null; usedCents:number; remainingCents:number|null; warning:boolean }
interface Entry { id:string; date:string; description:string; direction:string; amountCents:number }
const router = useRouter()
const session = useSession()
const month = ref('2026-12')
const scope = ref('personal')
const active = ref('top')
const nav = [['top','财务概览','▦'],['analysis','支出分析','◴'],['budget','预算用量','◫'],['entries','交易记录','☷']]
const data = ref<{summary:Summary; budget:Budget; rows:Entry[]; trend:{date:string; value:number|null}[]}>()
const error = ref('')
const fmt = new Intl.NumberFormat('zh-CN',{style:'currency',currency:'CNY'})
const money = (n:number)=>fmt.format(n/100)
const colors = ['#157358','#95bea3','#edb972','#829bbc','#bc8fb6']
const peak = computed(()=>Math.max(1,...(data.value?.trend.map(t=>t.value??0)??[])))
function offset(n:number) {
  const [y,m] = month.value.split('-').map(Number)
  return new Date(Date.UTC(y,m-1+n,1)).toISOString().slice(0,7)
}
function move(n:number) {
  const next=offset(n)
  if(next>='1900-01' && next<='2099-12') month.value=next
}
let revision=0
async function load(){
  const id=++revision
  error.value=''
  data.value=undefined
  if(!/^\d{4}-(0[1-9]|1[0-2])$/.test(month.value)||month.value<'1900-01'||month.value>'2099-12'){
    error.value='请选择 1900 至 2099 年之间的月份。'
    return
  }
  const get=async <T,>(url:string,date=month.value)=>
    (await api.get<T>(url,{params:{month:date,scope:scope.value}})).data
  try{
    const [summary,budget,entries,trend]=await Promise.all([
      get<Summary>('/reports/summary'),get<Budget>('/budgets'),get<{rows:Entry[]}>('/transactions'),
      Promise.all([-3,-2,-1].map(async n=>{
        const date=offset(n)
        const value=await get<Summary>('/reports/summary',date).then(s=>s.expenseCents).catch(()=>null)
        return {date,value}
      }))
    ])
    if(id!==revision)return
    trend.push({date:month.value,value:summary.expenseCents})
    data.value={summary,budget,rows:entries.rows.slice(0,5),trend}
  }catch(e){if(id===revision)error.value=errorText(e)}
}
watch([scope,month],load,{immediate:true})
function logout(){session.logout();void router.replace('/login')}
</script>

<template>
  <aside>
    <Brand/>
    <nav>
      <a v-for="[id,label,icon] in nav" :key="id" :href="'#'+id" :class="{active:active===id}" @click="active=id"><i aria-hidden="true">{{ icon }}</i>{{ label }}</a>
    </nav>
    <Landscape/>
  </aside>
  <main id="top" class="dashboard">
    <header><strong>家庭简账</strong><span>{{ session.user?.name }} · {{ session.user?.role==='admin'?'管理员':'成员' }}　<button @click="logout">退出登录</button></span></header>
    <div class="toolbar">
      <h1>财务概览</h1>
      <div class="switch"><button v-for="[key,label] in [['personal','个人'],['family','家庭']]" :key="key" :aria-pressed="scope===key" @click="scope=key">{{ label }}</button></div>
      <div class="date">
        <button aria-label="上个月" :disabled="!month" @click="move(-1)">‹</button>
        <input type="month" v-model="month" aria-label="账单月份" min="1900-01" max="2099-12">
        <button aria-label="下个月" :disabled="!month" @click="move(1)">›</button>
      </div>
    </div>
    <template v-if="data">
      <div class="metrics">
        <article><span>本月收入</span><i>↙</i><b>{{ money(data.summary.incomeCents) }}</b></article>
        <article><span>本月支出</span><i>↗</i><b>{{ money(data.summary.expenseCents) }}</b></article>
        <article><span>本月结余</span><i>＝</i><b>{{ money(data.summary.balanceCents) }}</b></article>
      </div>
      <div class="charts" id="analysis">
        <article>
          <h2>支出分类</h2>
          <p v-if="!data.summary.expenseCents">本月暂无支出</p>
          <div v-else v-for="(c,index) in data.summary.categoryBreakdown" :key="index" class="category">
            <div class="line"><span>{{ c.name }}　<small>{{ (100*c.amountCents/data.summary.expenseCents).toFixed(1) }}%</small></span>{{ money(c.amountCents) }}</div>
            <div class="track"><div :style="{width:100*c.amountCents/data.summary.expenseCents+'%',background:colors[index%colors.length]}"></div></div>
          </div>
        </article>
        <article>
          <h2>近四个月支出</h2>
          <div class="bars">
            <div v-for="t in data.trend" :key="t.date" :title="t.date">
              <small>{{ t.value===null?'不可用':money(t.value) }}</small>
              <div class="bar" :style="{height:110*(t.value??0)/peak+'px'}"></div>
              {{ Number(t.date.slice(-2)) }}月
            </div>
          </div>
          <button v-if="data.trend.some(t=>t.value===null)" @click="load">重试历史查询</button>
        </article>
      </div>
      <article id="budget">
        <div class="line"><h2>{{ scope==='family'?'家庭':'个人' }}预算</h2><small v-if="data.budget.warning" class="warn">已达到预警线</small></div>
        <p v-if="!data.budget.limitCents">本月尚未设置预算</p>
        <template v-else>
          <div class="line"><span>已用 {{ money(data.budget.usedCents) }} / {{ money(data.budget.limitCents) }}</span>{{ (100*data.budget.usedCents/data.budget.limitCents).toFixed(1) }}%</div>
          <div class="track"><div :style="{width:Math.min(100,100*data.budget.usedCents/data.budget.limitCents)+'%'}"></div></div>
          <p>剩余 {{ money(data.budget.remainingCents??0) }}</p>
        </template>
      </article>
      <article id="entries">
        <h2>最近交易</h2>
        <p v-if="!data.rows.length">本月暂无交易</p>
        <div class="entry" v-for="row in data.rows" :key="row.id">
          <small>{{ row.date.slice(5) }}</small><span>{{ row.description }}</span>
          <strong>{{ row.direction==='income'?'+':'−' }}{{ money(row.amountCents) }}</strong>
        </div>
      </article>
    </template>
    <p v-else-if="error" role="alert">{{error}} <button @click="load">重试</button></p>
    <p v-else role="status">正在读取账本…</p>
  </main>
</template>
