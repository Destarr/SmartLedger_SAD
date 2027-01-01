<script setup lang="ts">
import { Grid, Tickets, Upload, Wallet, House, ChatDotRound } from '@element-plus/icons-vue'
import Brand from './Brand.vue'
import Landscape from './Landscape.vue'
import { useRouter } from 'vue-router'
import { storeToRefs } from 'pinia'
import { useSession } from './stores/session'

defineProps<{title:string; hideFilters?:boolean; fixedScope?:boolean}>()
const router = useRouter()
const session = useSession()
const {month,scope}=storeToRefs(session)
function logout(){session.logout();void router.replace('/login')}
function offset(n:number) {
  const [y,m] = month.value.split('-').map(Number)
  return new Date(Date.UTC(y,m-1+n,1)).toISOString().slice(0,7)
}
function move(n:number) {
  const next=offset(n)
  if(next>='1900-01' && next<='2099-12') month.value=next
}

</script>
<template>
  <aside>
    <Brand/>
    <nav>
      <RouterLink to="/" active-class="active"><Grid aria-hidden='true'/>财务概览</RouterLink>
      <RouterLink to="/transactions" active-class="active"><Tickets aria-hidden='true'/>交易记录</RouterLink>
      <RouterLink to="/imports" active-class="active"><Upload aria-hidden='true'/>导入账单</RouterLink>
      <RouterLink to="/budget" active-class="active"><Wallet aria-hidden='true'/>个人预算</RouterLink>
      <RouterLink to="/family" active-class="active"><House aria-hidden='true'/>家庭协作</RouterLink>
      <RouterLink to="/advisor" active-class="active"><ChatDotRound aria-hidden='true'/>AI 财务助手</RouterLink>
    </nav>
    <Landscape/>
  </aside>
  <main id="top" class="dashboard">
    <header>
      <strong>家庭简账</strong>
      <span class="identity">
        <span class="nickname" :title="session.user?.name">{{ session.user?.name }}</span>
        · {{ session.user?.role==='admin'?'管理员':'成员' }}
        <button @click="logout">退出登录</button>
      </span>
    </header>
    <div class="toolbar">
      <h1>{{ title }}</h1>
      <div v-if="!hideFilters && !fixedScope" class="switch"><button v-for="[key,label] in [['personal','个人'],['family','家庭']]" :key="key" :aria-pressed="scope===key" @click="scope=key">{{ label }}</button></div>
      <div v-if="!hideFilters" class="date">
        <button aria-label="上个月" :disabled="!month" @click="move(-1)">‹</button>
        <input type="month" v-model="month" aria-label="账单月份" min="1900-01" max="2099-12">
        <button aria-label="下个月" :disabled="!month" @click="move(1)">›</button>
      </div>
    </div>
    <slot/>
  </main>
</template>

<style scoped>
header strong,.identity button{flex:none}
.identity{display:flex;min-width:0;align-items:center;gap:6px;white-space:nowrap}
.nickname{overflow:hidden;text-overflow:ellipsis}
</style>
