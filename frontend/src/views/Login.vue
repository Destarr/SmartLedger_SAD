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
import Brand from '../Brand.vue'
import Landscape from '../Landscape.vue'
const visible = ref(false)
</script>

<template>
  <main class="welcome">
    <section class="poster">
      <Brand/>
      <h2>个人收支，<br>家庭共享。</h2>
      <Landscape/>
    </section>
    <section class="login">
      <small>家庭简账</small>
      <h1>登录 SmartLedger</h1>
      <form @submit.prevent="submit">
        <label>用户名<input required v-model="username" autocomplete="username" placeholder="请输入用户名"></label>
        <div class="password">
          <label>密码<input required v-model="password" :type="visible?'text':'password'" autocomplete="current-password" placeholder="请输入密码"></label>
          <button type="button" @click="visible=!visible">{{ visible?'隐藏':'显示' }}</button>
        </div>
        <p v-if="error" role="alert">{{ error }}</p>
        <ElButton native-type="submit" type="primary" size="large" :loading="busy">登录</ElButton>
      </form>
      <p class="signup"><RouterLink to="/register">注册并创建家庭</RouterLink> · <RouterLink to="/register?mode=join">已有邀请码？注册加入</RouterLink></p>
      <details><summary>演示账号</summary>管理员 admin · 普通成员 member<br>演示密码 Demo123!</details>
    </section>
  </main>
</template>
<style scoped>
.signup{margin-top:22px;text-align:center}
</style>
