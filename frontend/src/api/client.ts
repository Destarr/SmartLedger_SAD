import axios from 'axios'

export const api = axios.create({ baseURL: '/api', timeout: 20000 })

export function errorText(error: unknown) {
  if (axios.isAxiosError(error)) {
    return error.response?.data?.message || '请求失败，请检查后端是否已启动。'
  }
  return '操作失败，请重试。'
}
