<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { useRouter } from 'vue-router'
import { api, errorText } from '../api/client'
import { useSession } from '../stores/session'

const router = useRouter()
const session = useSession()
const summary = ref<{ incomeCents: number; expenseCents: number; balanceCents: number }>()
const error = ref('')
const money = new Intl.NumberFormat('zh-CN', { style: 'currency', currency: 'CNY' })
async function load() {
  error.value = ''
  try {
    summary.value = (await api.get('/reports/summary', {
      params: { month: '2026-12', scope: 'personal' }
    })).data
  } catch (e) { error.value = errorText(e) }
}
function logout() {
  session.logout()
  void router.replace('/login')
}
onMounted(load)
</script>

<template>
  <main>
    <header><strong>SmartLedger</strong><span>{{ session.user?.name }} · <button @click="logout">退出登录</button></span></header>
    <h1>财务概览</h1>
    <p>2026 年 12 月 · 个人账本</p>
    <dl v-if="summary">
      <div><dt>收入</dt><dd>{{ money.format(summary.incomeCents / 100) }}</dd></div>
      <div><dt>支出</dt><dd>{{ money.format(summary.expenseCents / 100) }}</dd></div>
      <div><dt>结余</dt><dd>{{ money.format(summary.balanceCents / 100) }}</dd></div>
    </dl>
    <p v-else-if="error" role="alert">{{ error }} <button @click="load">重试</button></p>
    <p v-else role="status">正在读取账本…</p>
  </main>
</template>
