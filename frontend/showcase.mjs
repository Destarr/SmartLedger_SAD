import { preview } from 'vite'

await preview({
  configFile: false,
  preview: {
    host: '127.0.0.1', port: 5198, strictPort: true,
    proxy: { '/api': 'http://127.0.0.1:5098' }
  }
})
console.log('SmartLedger showcase: http://127.0.0.1:5198')
