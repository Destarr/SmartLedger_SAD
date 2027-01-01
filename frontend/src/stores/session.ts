import { defineStore } from 'pinia'
import { api } from '../api/client'

interface User {
  id: string
  name: string
  familyId: string
  familyName: string
  role: string
}

const key = 'smartledger.session'
export const useSession = defineStore('session', {
  state: () => ({ token: '', month: '2026-12', scope: 'personal', user: null as User | null }),
  actions: {
    async restore() {
      try {
        const saved = JSON.parse(sessionStorage.getItem(key) || 'null')
        if (!saved?.token) return
        this.token = saved.token
        const { data } = await api.get<User>('/auth/me')
        this.user = data
        if (/^\d{4}-(0[1-9]|1[0-2])$/.test(saved.month)) this.month = saved.month
        this.scope = saved.scope === 'family' ? 'family' : 'personal'
      } catch { this.logout() }
    },
    persist() {
      try {
        const { token, month, scope } = this
        if (token) sessionStorage.setItem(key, JSON.stringify({token, month, scope}))
        else sessionStorage.removeItem(key)
      } catch { /* Storage may be disabled. Keep the session in memory. */ }
    },
    async login(username: string, password: string) {
      const { data } = await api.post<{ token: string; user: User }>('/auth/login', { username, password })
      this.$patch(data)
    },
    async register(body: { username: string; name: string; password: string; familyName?: string; inviteCode?: string }) {
      const { data } = await api.post<{ token: string; user: User }>('/auth/register', body)
      this.$patch(data)
    },
    async join(inviteCode: string) {
      const { data } = await api.post<User>('/family/join', { inviteCode })
      this.user = data
    },
    logout() { this.$reset() }
  }
})
