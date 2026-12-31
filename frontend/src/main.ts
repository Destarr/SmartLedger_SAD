import { createApp } from 'vue'
import { createPinia } from 'pinia'
import { createRouter, createWebHistory, RouterView } from 'vue-router'
import { api } from './api/client'
import { useSession } from './stores/session'
import 'element-plus/theme-chalk/base.css'
import 'element-plus/theme-chalk/el-button.css'
import './style.css'

const app = createApp(RouterView)
app.use(createPinia())
const session = useSession()
const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', component: () => import('./views/Overview.vue') },
    { path: '/transactions', component: () => import('./views/Transactions.vue') },
    { path: '/imports', component: () => import('./views/Imports.vue') },
    { path: '/budget', component: () => import('./views/Budget.vue') },
    { path: '/family', component: () => import('./views/Family.vue') },
    { path: '/advisor', component: () => import('./views/Advisor.vue') },
    { path: '/login', component: () => import('./views/Login.vue') },
    { path: '/register', component: () => import('./views/Register.vue') },
    { path: '/:pathMatch(.*)*', redirect: '/' }
  ]
})
router.beforeEach(to => {
  const guest = to.path === '/login' || to.path === '/register'
  if (!session.token && !guest) return '/login'
  if (session.token && guest) return '/'
})
api.interceptors.request.use(config => {
  if (session.token) config.headers.Authorization = 'Bearer ' + session.token
  return config
})
api.interceptors.response.use(response => response, error => {
  if (error.response?.status === 401 && session.user && session.token &&
      error.config?.headers.Authorization === 'Bearer ' + session.token) {
    session.logout()
    void router.replace('/login')
  }
  return Promise.reject(error)
})
async function start() {
  await session.restore()
  session.$subscribe(() => session.persist(), { flush: 'sync' })
  app.use(router).mount('#app')
}
void start()
