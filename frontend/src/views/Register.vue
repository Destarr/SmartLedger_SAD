<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElButton } from 'element-plus'
import Brand from '../Brand.vue'
import Landscape from '../Landscape.vue'
import { useSession } from '../stores/session'
import { errorText } from '../api/client'

const router = useRouter()
const session = useSession()
const username = ref(''), name = ref(''), password = ref(''), confirmation = ref('')
const familyName = ref(''), code = ref('')
const joining = ref(useRoute().query.mode === 'join'), visible = ref(false), busy = ref(false)
const error = ref('')

async function submit() {
  if (busy.value) return
  error.value = ''
  if (!name.value.trim()) { error.value = '请填写昵称。'; return }
  if (password.value !== confirmation.value) { error.value = '两次输入的密码不一致。'; return }
  if (joining.value && !code.value.trim()) { error.value = '请填写家庭邀请码。'; return }
  busy.value = true
  try {
    await session.register({
      username: username.value.trim(), name: name.value.trim(), password: password.value,
      ...(joining.value ? { inviteCode: code.value.trim() } : { familyName: familyName.value.trim() })
    })
    await router.replace('/family')
  } catch (e) { error.value = errorText(e) }
  finally { busy.value = false }
}
</script>

<template>
  <main class="welcome">
    <section class="poster">
      <Brand/>
      <h2>个人收支，<br>家庭共享。</h2>
      <Landscape/>
    </section>
    <section class="login register">
      <small>家庭简账</small>
      <h1>创建账号</h1>
      <form @submit.prevent="submit" @input="error=''">
        <label>用户名
          <input required v-model.trim="username" autocomplete="username" pattern="[A-Za-z0-9_]{3,32}"
                 maxlength="32" placeholder="3–32 位字母、数字或下划线" title="3–32 位英文字母、数字或下划线">
        </label>
        <label>昵称<input required v-model="name" maxlength="20" autocomplete="nickname" placeholder="家庭成员看到的名字"></label>
        <div class="password">
          <label>密码<input required v-model="password" :type="visible?'text':'password'" autocomplete="new-password"
                   minlength="8" maxlength="128" placeholder="至少 8 位"></label>
          <button type="button" :aria-label="visible?'隐藏两处密码':'显示两处密码'" @click="visible=!visible">{{ visible?'隐藏':'显示' }}</button>
        </div>
        <label>确认密码<input required v-model="confirmation" :type="visible?'text':'password'" autocomplete="new-password" placeholder="再次输入密码"></label>
        <div class="switch" role="group" aria-label="家庭设置">
          <button type="button" :disabled="busy" :aria-pressed="!joining" @click="joining=false; error=''">创建家庭</button>
          <button type="button" :disabled="busy" :aria-pressed="joining" @click="joining=true; error=''">使用邀请码</button>
        </div>
        <label v-if="joining">家庭邀请码
          <input required v-model.trim="code" maxlength="8" minlength="8" autocapitalize="characters"
                 autocomplete="off" placeholder="管理员发来的 8 位邀请码">
        </label>
        <label v-else>家庭名称（选填）
          <input v-model="familyName" maxlength="24" :placeholder="(name.trim()||'我')+'的家'">
        </label>
        <p>{{ joining?'你将以普通成员身份加入家庭。':'你将成为管理员，注册后可以邀请家人。' }}个人账单默认仅自己可见。</p>
        <p v-if="error" role="alert">{{ error }}</p>
        <ElButton native-type="submit" type="primary" size="large" :loading="busy">{{ joining?'注册并加入家庭':'注册并创建家庭' }}</ElButton>
      </form>
      <p class="back">已有账号？ <RouterLink to="/login">返回登录</RouterLink></p>
    </section>
  </main>
</template>

<style scoped>
.register{width:min(390px,84%);padding:30px 0}
h1{margin-bottom:18px}
form{gap:14px}
label{gap:5px}
.switch{background:#edf5f0}
.switch button{flex:1;border-radius:7px;padding:8px}
.back{margin-top:18px;text-align:center}
@media(max-width:740px){
 .poster{height:82px;padding:24px 8vw}
 .poster .land{width:120px}
 .register{padding:18px 0 30px}
 input{font-size:16px}
}
</style>
