<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { api, errorText } from './api/client'

interface Budget {
  limitCents: number | null
  usedCents: number
  remainingCents: number | null
  thresholdPercent: number
  warning: boolean
}
const props = defineProps<{ month:string; scope:'personal'|'family'; readonly?:boolean }>()
const editing = ref(props.scope==='personal')
const budget = ref<Budget>()
const amount = ref('')
const threshold = ref(80)
const busy = ref(false)
const error = ref('')
const success = ref('')
const fmt = new Intl.NumberFormat('zh-CN',{ style:'currency', currency:'CNY' })
const money = (cents:number) => fmt.format(cents / 100)
const remaining = computed(() => budget.value?.remainingCents ?? 0)
const percent = computed(() => budget.value?.limitCents
  ? budget.value.usedCents * 100 / budget.value.limitCents : 0)

function populate(data:Budget) {
  budget.value = data
  amount.value = data.limitCents === null ? '' : (data.limitCents / 100).toFixed(2)
  threshold.value = data.thresholdPercent
}
async function load() {
  error.value = ''
  if (!/^\d{4}-(0[1-9]|1[0-2])$/.test(props.month) || props.month<'1900-01'||props.month>'2099-12') {
    error.value = '请选择有效月份。'
    return
  }
  busy.value = true
  try {
    const { data } = await api.get<Budget>('/budgets',{ params:{month:props.month,scope:props.scope} })
    populate(data)
  } catch(e) { error.value = errorText(e) }
  finally { busy.value = false }
}
async function save() {
  if (busy.value || props.readonly) return
  success.value = error.value = ''
  const match = /^(\d{1,9})(?:\.(\d{1,2}))?$/.exec(amount.value.trim())
  const cents = match ? Number(match[1] + (match[2] ?? '').padEnd(2,'0')) : 0
  if (!cents) {
    error.value = '请输入 0.01 至 999999999.99 元的金额，最多两位小数。'
    return
  }
  if (!Number.isInteger(threshold.value) || threshold.value<1 || threshold.value>100) {
    error.value = '预警比例应为 1 至 100 的整数。'
    return
  }
  busy.value = true
  try {
    const {data} = await api.put<Budget>('/budgets/'+props.scope+'/'+props.month,
      { limitCents:cents, thresholdPercent:threshold.value })
    populate(data)
    if(props.scope==='family') editing.value=false
    success.value = props.month+' 预算已保存'
  } catch(e) { error.value = errorText(e) }
  finally { busy.value = false }
}
onMounted(load)
</script>

<template>
  <p v-if="busy&&!budget" role="status">正在读取预算…</p>
  <template v-if="budget">
    <div class="metrics">
      <article><span>月度额度</span><b>{{ budget.limitCents ? money(budget.limitCents) : '未设置' }}</b></article>
      <article><span>本月支出</span><b>{{ money(budget.usedCents) }}</b></article>
      <article :class="{over:remaining<0}"><span>{{ remaining<0?'超支金额':'剩余额度' }}</span>
        <b>{{ budget.limitCents ? money(Math.abs(remaining)) : '—' }}</b></article>
    </div>
    <section class="panels" :class="{single:readonly||!editing}">
      <article>
        <div class="line">
          <h2>{{budget.limitCents?'预算使用进度':'尚未设置额度'}}</h2>
          <button v-if="!readonly && scope==='family'" :aria-expanded="editing" :disabled="busy" @click="editing=!editing;populate(budget);error=success=''">{{editing?'取消编辑':'调整预算'}}</button>
        </div>
        <template v-if="budget.limitCents">
          <div class="rate" :class="{danger:remaining<0,caution:remaining>=0&&budget.warning}">{{ percent.toFixed(1) }}%</div>
          <div class="track" :class="{alert:budget.warning,exceeded:remaining<0}">
            <div :style="{width:Math.min(100,percent)+'%'}"></div>
            <i :style="{left:budget.thresholdPercent+'%'}"></i>
          </div>
          <p>预警线 {{ budget.thresholdPercent }}%</p>
          <p :class="{warn:budget.warning}" role="status">{{ remaining<0?'已超支 '+money(-remaining):remaining===0?'本月预算已用完':budget.warning?'已达到预警线，还可支出 '+money(remaining):'当前支出低于预警线' }}</p>
        </template>
        <p v-else>本月尚未设置预算。设置后，本月已有支出也会计入用量。</p>
        <RouterLink to="/transactions">查看当月交易 →</RouterLink>
      </article>
      <article v-if="!readonly && editing">
        <h2>{{ budget.limitCents?'调整预算':'设置预算' }}</h2>
        <form novalidate @submit.prevent="save" @input="success=error=''">
          <label>月度额度（元）<input v-model="amount" inputmode="decimal" placeholder="例如 200.00" :disabled="busy"></label>
          <label>预警比例（%）<input v-model.number="threshold" type="number" min="1" max="100" :disabled="busy"></label>
          <small>支出达到或超过设定比例时，概览和预算页会显示提醒。</small>
          <button :disabled="busy">{{ busy?'保存中…':'保存预算' }}</button>

        </form>
      </article>
    </section>
    <p v-if="success" class="success" role="status">{{success}}</p>
  </template>
  <p v-if="error" role="alert">{{ error }} <button v-if="!budget" @click="load">重试</button></p>
</template>

<style scoped>
.panels{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,325px),1fr));gap:20px;margin-top:20px}
.rate{font-size:38px;font-weight:650;margin-top:30px}
.track{position:relative;height:14px}
.track i{position:absolute;top:0;bottom:0;width:3px;background:#16352c;transform:translateX(-100%)}
.alert div{background:#df9229}
.exceeded div,.metrics article.over{background:#963e2f}
form{margin-top:20px;gap:14px}
button{background:#126749;color:white;padding:11px;border-radius:9px}
a{display:inline-block;margin-top:24px;color:#126749}
[role=alert]{margin-top:14px}

.panels.single{grid-template-columns:1fr}
.rate.danger{color:#992e25}
.rate.caution{color:#92520e}
.line{flex-wrap:wrap}
.line button{padding:7px 13px}
.rate{margin-top:12px}

</style>
