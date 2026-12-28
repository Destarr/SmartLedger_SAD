<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { storeToRefs } from 'pinia'
import LedgerLayout from '../LedgerLayout.vue'
import { api, errorText } from '../api/client'
import { useSession } from '../stores/session'

interface Category { id:string; name:string; direction:string }
interface Entry {
  id:string; ownerId:string; date:string; description:string; amountCents:number
  direction:string; visibility:string; categoryId:string|null; categorySource?:string
}
const sources:Record<string,string>={
  rules:'规则分类', deepseek:'DeepSeek 分类', manual:'人工分类',
  unknown:'来源未知', uncategorized:'待确认'
}
const session=useSession()
const {month,scope}=storeToRefs(session)
const rows=ref<Entry[]>([])
const categories=ref<Category[]>([])
const query=ref(''), direction=ref(''), category=ref(''), visibility=ref('')
const loading=ref(false), error=ref(''), notice=ref('')
const modal=ref<HTMLDialogElement>()
const selected=ref<Entry>()
const action=ref<'category'|'visibility'>('category')
const choice=ref(''), saving=ref(false), failure=ref('')
const fmt=new Intl.NumberFormat('zh-CN',{style:'currency',currency:'CNY'})
const filtered=computed(()=>rows.value.filter(r=>
  r.description.toLowerCase().includes(query.value.trim().toLowerCase()) &&
  (!direction.value || r.direction===direction.value) &&
  (!category.value || (r.categoryId??'none')===category.value) &&
  (!visibility.value || r.visibility===visibility.value)
))
const name=(r:Entry)=>categories.value.find(c=>c.id===r.categoryId)?.name??'待分类'
function reset(){
  query.value=direction.value=category.value=visibility.value=''
}
let version=0
async function load(){
  const id=++version
  rows.value=[]
  notice.value=error.value=''
  loading.value=true
  try{
    if(!month.value || month.value<'1900-01'||month.value>'2099-12'){
      error.value='请选择有效月份。'
      return
    }
    const params={month:month.value,scope:scope.value}
    const [list,types]=await Promise.all([
      api.get<{rows:Entry[]}>('/transactions',{params}), api.get<Category[]>('/categories')
    ])
    if(id===version){
      rows.value=list.data.rows
      categories.value=types.data
    }
  }catch(e){if(id===version)error.value=errorText(e)}
  finally{if(id===version)loading.value=false}
}
watch([month,scope],()=>{reset();void load()},{immediate:true})
if(useRoute().query.pending==='1') category.value='none'
function edit(row:Entry,kind:'category'|'visibility'){
  selected.value=row
  action.value=kind
  choice.value=row.categoryId??''
  failure.value=''
  modal.value?.showModal()
}
async function save(){
  const row=selected.value
  if(!row||saving.value)return
  saving.value=true
  failure.value=''
  const body=action.value==='category'?{categoryId:choice.value||null}:
    {visibility:row.visibility==='family'?'private':'family'}
  try{
    const {data}=await api.patch<Entry>('/transactions/'+row.id+'/'+action.value,body)
    rows.value=rows.value.map(r=>r.id===data.id?data:r)
      .filter(r=>scope.value==='personal'||r.visibility==='family')
    notice.value=row.description+' · '+(action.value==='category'?'分类已更新为'+name(data):
      data.visibility==='family'?'已共享给家庭':'已设为仅自己可见')
    modal.value?.close()
  }catch(e){failure.value=errorText(e)}
  finally{saving.value=false}
}
</script>
<template>
  <LedgerLayout title="交易记录">
    <article>
      <div class="filters">
        <input type="search" v-model="query" placeholder="搜索交易描述" aria-label="搜索交易描述">
        <select v-model="direction" aria-label="收支方向"><option value="">全部收支</option><option value="expense">支出</option><option value="income">收入</option></select>
        <select v-model="category" aria-label="类别筛选">
          <option value="">全部类别</option><option value="none">待分类</option>
          <option v-for="c in categories" :key="c.id" :value="c.id">{{ c.name }}</option>
        </select>
        <select v-if="scope==='personal'" v-model="visibility" aria-label="可见性">
          <option value="">全部可见性</option><option value="private">仅自己</option><option value="family">家庭共享</option>
        </select>
        <button @click="reset">重置</button>
        <RouterLink class="primary" to="/imports">＋ 导入账单</RouterLink>
      </div>
      <p v-if="loading" role="status">正在读取账单…</p>
      <p v-else-if="error" role="alert">{{ error }} <button @click="load">重试</button></p>
      <template v-else>
        <p role="status" :class="{success:notice}">{{ notice }}　共 {{ filtered.length }} 笔</p>
        <p v-if="!filtered.length">{{ rows.length?'没有匹配的记录，请调整筛选条件。':'本月暂无交易。' }}</p>
        <table v-else>
          <thead><tr><th>日期</th><th>交易描述</th><th>类别</th><th>金额</th><th>可见性</th></tr></thead>
          <tbody><tr v-for="r in filtered" :key="r.id">
            <td>{{ r.date }}</td><td>{{ r.description }}</td>
            <td>
              <button v-if="r.ownerId===session.user?.id" :class="{pending:!r.categoryId}" @click="edit(r,'category')">{{ name(r) }} ▾</button>
              <span v-else>{{ name(r) }}</span>
              <small v-if="r.categoryId" class="source" :data-source="r.categorySource" :class="{ai:r.categorySource==='deepseek'}">{{ sources[r.categorySource??'unknown']??'来源未知' }}</small>
            </td>
            <td :class="{income:r.direction==='income'}">{{ r.direction==='income'?'+':'−' }}{{ fmt.format(r.amountCents/100) }}</td>
            <td><button v-if="r.ownerId===session.user?.id" @click="edit(r,'visibility')">{{ r.visibility==='family'?'家庭共享':'仅自己' }} ▾</button><small v-else>成员共享 · 只读</small></td>
          </tr></tbody>
        </table>
      </template>
    </article>
    <dialog ref="modal" aria-labelledby="edit-title" @cancel="saving && $event.preventDefault()">
      <form v-if="selected" @submit.prevent="save">
        <h2 id="edit-title">{{ action==='category'?'修正交易分类':selected.visibility==='private'?'共享给家庭？':'取消家庭共享？' }}</h2>
        <div>{{ selected.description }} · {{ fmt.format(selected.amountCents/100) }}</div>
        <label v-if="action==='category'">交易类别
          <select v-model="choice" :disabled="saving">
            <option value="">待分类</option>
            <option v-for="c in categories.filter(c=>c.direction===selected?.direction)" :value="c.id" :key="c.id">{{ c.name }}</option>
          </select>
        </label>
        <small v-else>{{ selected.visibility==='private'?'家庭成员将看到这笔交易的详情，金额将计入家庭统计。':'该记录将从家庭账本和统计中移除，个人账本仍会保留。' }}</small>
        <div role="alert" v-if="failure">{{ failure }}</div>
        <div class="line"><button type="button" :disabled="saving" @click="modal?.close()">取消</button><button class="primary" :disabled="saving">{{ saving?'保存中…':'确认保存' }}</button></div>
      </form>
    </dialog>
  </LedgerLayout>
</template>
<style scoped>
.source{display:block;font-size:12px;margin:4px 0 0 4px}
.source.ai{color:#126749;font-weight:650}
.filters{display:flex;flex-wrap:wrap;gap:10px}
input,select{border:1px solid #d6e2dc;background:white;font:inherit;color:inherit;border-radius:8px;padding:9px;min-width:0}
input{flex:1 1 180px}
table{border-collapse:collapse;width:100%;margin-top:14px;text-align:left}
th,td{padding:17px 10px;border-bottom:1px solid #e8eee9}
th{background:#f4f7f5;color:#587066;font-size:14px}
td:not(:nth-child(2)){white-space:nowrap}
td:nth-child(2){width:32%;overflow-wrap:anywhere}
td:nth-child(4){font-weight:650}
td button,.primary{background:#edf6f0;border-radius:7px;padding:6px 10px}
.income{color:#147654}
td .pending{background:#fff1dd;color:#934109}
dialog{width:min(420px,92%);border:0;border-radius:16px;color:inherit;padding:28px}
dialog::backdrop{background:#062c2377}
.primary{background:#126749;color:white;padding:9px 20px}
@media(max-width:820px),(min-width:1001px) and (max-width:1140px){
  thead{display:none}
  tr{display:grid;grid-template-columns:1fr auto;gap:8px;padding:16px 0;border-bottom:1px solid #dde7e0}
  td{border:0;padding:0}
  td:first-child{grid-column:1/-1;color:#60756a;font-size:13px}
  td:nth-child(2){width:auto}
  td:nth-child(4){grid-area:2/2;text-align:right}
  td:last-child{text-align:right}
}

th:nth-child(4),td:nth-child(4){text-align:right}
.source{padding:2px 7px;border-radius:6px;width:fit-content;background:#f1f4f2}
.source.ai{background:#dcf4e9}
.source[data-source=manual]{background:#edf0fa;color:#394e89}
@media(max-width:740px){
 .filters{display:grid;grid-template-columns:1fr 1fr;gap:8px}
 .filters input{grid-column:1/-1;width:100%}
 .filters .primary{grid-area:2/2;text-align:center;align-self:center}
 .filters select{width:100%}
}
</style>
