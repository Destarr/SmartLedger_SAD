import { defineStore } from 'pinia'
import { api } from '../api/client'

interface User {
  id: string
  name: string
  familyId: string
  familyName: string
  role: string
}

export const useSession = defineStore('session', {
  state: () => ({ token: '', month: '2026-12', scope: 'personal', user: null as User | null }),
  actions: {
    async login(username: string, password: string) {
      const { data } = await api.post<{ token: string; user: User }>('/auth/login', { username, password })
      this.$patch(data)
    },
    logout() { this.$reset() }
  }
})
