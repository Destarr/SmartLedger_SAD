<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { useRouter, onBeforeRouteLeave } from 'vue-router'
import axios from 'axios'
import { api, errorText } from '../api/client'
import { useSession } from '../stores/session'
import LedgerLayout from '../LedgerLayout.vue'

interface Row {
  rowId:number; date:string; description:string; amountCents:number
  direction:string; duplicate:boolean
}
interface Preview { importId:string; rows:Row[]; errors:{rowId:number;message:string}[] }
interface Result {
  importedCount:number; skippedCount:number; uncategorizedCount:number; aiStatus:string
  ruleClassifiedCount?:number; aiClassifiedCount?:number
}
const messages:Record<string,string>={
  rules:'全部由本地规则分类', disabled:'模型未启用，使用本地规则',
  degraded:'模型不可用，未识别的记录保留为待分类',
  partial:'模型仅返回部分有效分类，请检查待分类记录',
  deepseek:'使用了本地规则和 DeepSeek 辅助分类'
}
const router=useRouter()
const session=useSession()
const accounts=ref<{id:string;name:string}[]>([])
const account=ref(''), file=ref<File>(), batch=ref<Preview>(), result=ref<Result>()
const keep=ref<number[]>([]), error=ref(''), busy=ref(false), conflict=ref(false)
const step=computed(()=>result.value?3:batch.value?2:1)
// Imports.Preview seeds its duplicate set from the account before scanning the file.
// A duplicate on the first occurrence therefore means the account already contains it.
const reasons=computed(()=>{
  const first=new Map<string,Row>()
  const labels=new Map<number,string>()
  for(const row of batch.value?.rows??[]){
    const key=JSON.stringify([row.date,row.description,row.amountCents,row.direction])
    const prior=first.get(key)
    if(!prior) first.set(key,row)
    if(!row.duplicate) continue
    const matches=[]
    if(prior) matches.push('与第 '+prior.rowId+' 行相同')
    if((prior??row).duplicate) matches.push('账本已有相同记录')
    labels.set(row.rowId,matches.join(' · '))
  }
  return labels
})
const months=computed(()=>{
  const ids=new Set(keep.value)
  return [...new Set(batch.value?.rows.filter(r=>ids.has(r.rowId)).map(r=>r.date.slice(0,7)))].sort().reverse()
})
const month=ref('')
const money=new Intl.NumberFormat('zh-CN',{style:'currency',currency:'CNY'})
async function init(){
  busy.value=true
  error.value=''
  try{
    accounts.value=(await api.get('/accounts')).data
    account.value=accounts.value[0]?.id??''
    if(!account.value)error.value='没有可用账户'
  }catch(e){error.value=errorText(e)}
  finally{busy.value=false}
}
onMounted(init)
onBeforeRouteLeave(()=>!busy.value||!session.token||!batch.value)
function reset(){
  file.value=batch.value=result.value=undefined
  conflict.value=false
  error.value=''
  keep.value=[]
}
function choose(event:Event){
  file.value=(event.target as HTMLInputElement).files?.[0]
  error.value=''
}
async function preview(){
  if(!file.value||!account.value||busy.value)return
  if(!file.value.size||file.value.size>1048576){
    error.value='文件不能为空或超过 1 MiB'
    return
  }
  const body=new FormData()
  body.append('accountId',account.value)
  body.append('file',file.value)
  busy.value=true
  error.value=''
  try{
    const {data}=await api.post<Preview>('/imports/preview',body)
    batch.value=data
    keep.value=data.rows.filter(r=>!r.duplicate).map(r=>r.rowId)
  }catch(e){error.value=errorText(e)}
  finally{busy.value=false}
}
async function confirmBatch(){
  if(!batch.value||busy.value||!keep.value.length||conflict.value||result.value)return
  busy.value=true
  error.value=''
  month.value=months.value[0]??session.month
  try{
    result.value=(await api.post<Result>('/imports/'+batch.value.importId+'/confirm',{keepRowIds:keep.value})).data
    window.scrollTo(0,0)
  }catch(e){
    conflict.value=axios.isAxiosError(e)&&e.response?.status===409
    error.value=conflict.value?'该批次已确认，请查看交易记录。':errorText(e)
  }finally{busy.value=false}
}
function view(pending=false){
  session.scope='personal'
  session.month=month.value
  void router.push({path:'/transactions',query:pending?{pending:'1'}:{}})
}
</script>
<template>
  <LedgerLayout title="导入账单" hide-filters>
    <ol><li v-for="(title,i) in ['上传文件','核对记录','导入结果']" :key="title" :class="{active:step===i+1}">{{i+1}}　{{title}}</li></ol>
    <article v-if="!batch">
      <form @submit.prevent="preview">
        <label>个人记账账户<select v-model="account" :disabled="busy">
          <option v-for="a in accounts" :key="a.id" :value="a.id">{{a.name}}</option>
        </select></label>
        <label class="file">选择 CSV 账单<input type="file" accept=".csv,text/csv" :disabled="busy" @change="choose">
          <strong v-if="file">{{file.name}} · {{(file.size/1024).toFixed(1)}} KiB</strong>
          <small>UTF-8 编码 · 最多 500 行 · 不超过 1 MiB</small>
        </label>
        <a href="/sample.csv" download>下载示例账单 ↓</a>
        <small>表头为 date,description,amount,direction。金额单位为元，方向填写 income 或 expense。</small>
        <div><button class="primary" :disabled="busy||!file||!account">{{busy?'加载中…':'校验并预览'}}</button></div>
      </form>
      <button v-if="!accounts.length&&!busy" @click="init">重试加载账户</button>
    </article>
    <article v-else-if="result">
      <h2>导入完成 · 仅自己可见</h2>
      <div class="counts" role="status">
        <span>已导入<b>{{result.importedCount}} 笔</b></span>
        <span>跳过<b>{{result.skippedCount}} 笔</b></span>
        <span>待分类<b>{{result.uncategorizedCount}} 笔</b></span>
        <span>无效<b>{{batch.errors.length}} 行</b></span>
      </div>
      <p v-if="result.ruleClassifiedCount!=null && result.aiClassifiedCount!=null" class="breakdown">
        <strong>导入时分类</strong>
        <span>规则分类 {{result.ruleClassifiedCount}} 笔</span>
        <span>DeepSeek 分类 {{result.aiClassifiedCount}} 笔</span>
        <span>待分类 {{result.uncategorizedCount}} 笔</span>
      </p>
      <p v-else>已导入的交易中，{{result.importedCount-result.uncategorizedCount}} 笔已自动分类。</p>
      <p>{{messages[result.aiStatus]??'请核对分类结果'}}</p>
      <div class="actions">
        <select v-model="month" aria-label="查看月份"><option v-for="m in months" :key="m">{{m}}</option></select>
        <button class="primary" @click="view()">查看当月交易</button>
        <button v-if="result.uncategorizedCount" @click="view(true)">处理当月待分类</button>
        <button @click="reset">继续导入</button>
      </div>
    </article>
    <article v-else>
      <h2>{{file?.name}}</h2>
      <p>有效 {{batch.rows.length}} 行，含 {{batch.rows.filter(r=>r.duplicate).length}} 条疑似重复。仅勾选的记录会入账。</p>
      <details v-if="batch.errors.length" open>
        <summary>{{batch.errors.length}} 行无效，不会导入</summary>
        <div v-for="e in batch.errors" :key="e.rowId">第 {{e.rowId}} 行 · {{e.message}}</div>
      </details>
      <div class="scroll" tabindex="0" aria-label="核对交易记录">
        <table><thead><tr><th>保留</th><th>行号</th><th>日期</th><th>描述</th><th>金额</th><th>状态</th></tr></thead>
        <tbody><tr v-for="r in batch.rows" :key="r.rowId">
          <td><input type="checkbox" v-model="keep" :value="r.rowId" :aria-label="'保留第'+r.rowId+'行'" :disabled="busy||conflict"></td>
          <td class="rownum">{{r.rowId}}</td><td>{{r.date}}</td><td>{{r.description}}</td>
          <td>{{r.direction==='income'?'+':'−'}}{{money.format(r.amountCents/100)}}</td>
          <td :class="{warn:r.duplicate}">{{r.duplicate ? reasons.get(r.rowId) ?? '疑似重复' : '有效'}}</td>
        </tr></tbody></table>
      </div>
      <p>启用 DeepSeek 时，确认后可能发送未识别交易的行号、描述及收支方向。请使用合成数据。</p>
      <div class="actions">
        <span role="status">已选 {{keep.length}} / {{batch.rows.length}} 笔</span>
        <button v-if="conflict" @click="view()">查看交易记录</button>
        <button v-else class="primary" :disabled="!keep.length||busy" @click="confirmBatch">{{busy?'正在分类并写入…':'确认导入 '+keep.length+' 笔'}}</button>
        <button :disabled="busy" @click="reset">重新上传</button>
      </div>
    </article>
    <p v-if="error" role="alert">{{error}}</p>
  </LedgerLayout>
</template>
<style scoped>
.breakdown{display:flex;flex-wrap:wrap;gap:8px 24px;color:#155642}
.counts{display:grid;grid-template-columns:repeat(auto-fit,minmax(120px,1fr));gap:12px;margin-top:18px}
.counts span{padding:16px;background:#eff7f2;border-radius:12px;color:#446258}
.counts b{display:block;font-size:24px;color:#125642}
ol,.actions{display:flex;gap:12px;flex-wrap:wrap;padding:0}
li{list-style:none;flex:1;text-align:center;color:#587066;border-bottom:3px solid #dce6df;padding:10px 0}
.active{color:#126749;border-color:#126749;font-weight:700}
.file{background:#f2f9f4;padding:24px;border:1px dashed #86b19e;border-radius:12px;overflow:hidden}
select,button{padding:10px 16px;border-radius:8px;font:inherit}
select{background:white;border:1px solid #cad8d1;color:inherit}
.primary{background:#126749;color:white}
button:disabled{opacity:.55;cursor:not-allowed}
.actions,details,.scroll,[role=alert]{margin-top:18px}
details{padding:12px;background:#fff4e6;color:#854719;border-radius:8px}
.scroll{overflow:auto;max-height:48vh}
table{border-collapse:collapse;width:100%;white-space:nowrap;text-align:left}
td,th{padding:10px;border-bottom:1px solid #e3ece6}
th{position:sticky;top:0;background:#edf5ee}
input[type=checkbox]{width:18px;height:18px;accent-color:#126749}
@media(max-width:600px){li{font-size:12px}.file{padding:12px}}

.file input{background:white;border:0;padding:8px;max-width:100%}
.file input::file-selector-button{border:0;background:#d9eee1;color:#124c39;padding:10px;border-radius:7px;margin-right:10px;cursor:pointer}
td:nth-child(5),th:nth-child(5){text-align:right}
@media(max-width:800px){
 .scroll{max-height:56vh}
 table,tbody{display:block;white-space:normal}
 thead{position:absolute;clip-path:inset(50%);width:1px;height:1px;overflow:hidden}
 tr{display:grid;grid-template-columns:32px 1fr auto;align-items:center;gap:7px;padding:12px 4px;border-bottom:1px solid #dce6df}
 td{border:0;padding:0;min-width:0}
 td:first-child{grid-row:1/3;grid-column:1}
 td:nth-child(4){grid-area:1/2;font-weight:600}
 td:nth-child(5){grid-area:1/3;font-weight:600}
 td:nth-child(3){grid-area:2/2;color:#587066;font-size:13px}
 .rownum{grid-area:2/3;text-align:right;color:#587066;font-size:13px}
 .rownum::before{content:'行号 '}
 td:last-child{grid-column:2/-1;font-size:13px}
 td:last-child:not(.warn){color:#126749}
}
</style>
