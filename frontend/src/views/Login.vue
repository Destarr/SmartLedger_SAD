<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElButton } from 'element-plus'
import { useSession } from '../stores/session'
import { errorText } from '../api/client'

const router = useRouter()
const session = useSession()
const username = ref('')
const password = ref('')
const busy = ref(false)
const error = ref('')
async function submit() {
  if (busy.value) return
  busy.value = true
  error.value = ''
  try {
    await session.login(username.value.trim(), password.value)
    await router.replace('/')
  } catch (e) { error.value = errorText(e) }
  finally { busy.value = false }
}
</script>

<template>
  <main class="login">
    <strong>SmartLedger</strong>
    <h1>登录家庭简账</h1>
    <form @submit.prevent="submit">
      <label>用户名<input required v-model="username" autocomplete="username"></label>
      <label>密码<input required v-model="password" type="password" autocomplete="current-password"></label>
      <p v-if="error" role="alert">{{ error }}</p>
      <ElButton native-type="submit" type="primary" size="large" :loading="busy">登录</ElButton>
    </form>
  </main>
</template>
