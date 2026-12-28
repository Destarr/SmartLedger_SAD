<script setup lang="ts">
import { onMounted, onBeforeUnmount, ref } from 'vue'
import { init, use } from 'echarts/core'
import { LineChart, PieChart } from 'echarts/charts'
import { GridComponent, TooltipComponent, LegendComponent } from 'echarts/components'
import { SVGRenderer } from 'echarts/renderers'

use([LineChart, PieChart, GridComponent, TooltipComponent, LegendComponent, SVGRenderer])
const props=defineProps<{
  trend:{ date:string; income:number|null; value:number|null }[]
  categories:{ name:string; amountCents:number }[]
  total:number
}>()
const colors=['#12694e','#83bd95','#edb758','#648cac','#b590ba','#c4785f','#596771','#a9b552']
const fmt=new Intl.NumberFormat('zh-CN',{style:'currency',currency:'CNY'})
const money=(v:number)=>fmt.format(v/100)
const plot=ref<HTMLDivElement>()
const ring=ref<HTMLDivElement>()
const charts:ReturnType<typeof init>[]=[]
let observer:ResizeObserver
function mount(element:HTMLDivElement){
  const chart=init(element,undefined,{renderer:'svg'})
  charts.push(chart)
  observer.observe(element)
  return chart
}
onMounted(()=>{
  observer=new ResizeObserver(()=>charts.forEach(c=>c.resize()))
  const tooltip={renderMode:'richText',confine:true,valueFormatter:(v:number)=>v==null?'不可用':money(v)}
  if(ring.value)mount(ring.value).setOption({
    color:colors,tooltip,
    series:[{type:'pie',radius:['66%','89%'],label:{show:false},padAngle:props.categories.length>1?2:0,
      data:props.categories.map(c=>({name:c.name,value:c.amountCents}))}]
  })
  if(plot.value)mount(plot.value).setOption({
    color:['#127052','#d18136'],tooltip:{...tooltip,trigger:'axis'},
    legend:{top:8,right:0,itemWidth:16,itemHeight:9},
    grid:{left:6,right:20,top:52,bottom:8,containLabel:true},
    xAxis:{type:'category',data:props.trend.map(t=>t.date),axisTick:{show:false},
      axisLine:{show:false},axisLabel:{formatter:(s:string)=>Number(s.slice(-2))+'月'}},
    yAxis:{type:'value',min:0,splitNumber:4,minInterval:1,
      axisLabel:{formatter:(v:number)=>v>=1000000?v/1000000+'万':String(v/100)},
      splitLine:{lineStyle:{color:'#e6eeea',type:'dashed'}}},
    series:['income','value'].map((key,i)=>({name:i?'支出':'收入',type:'line',symbolSize:8,
      lineStyle:{width:3},areaStyle:{opacity:0.06},data:props.trend.map(t=>key==='income'?t.income:t.value)}))
  })
})
onBeforeUnmount(()=>{observer?.disconnect();charts.forEach(c=>c.dispose())})
</script>
<template>
  <article>
    <h2>支出分类</h2>
    <p v-if="!total">本月暂无支出</p>
    <div v-else class="split">
      <div ref="ring" class="ring" aria-hidden="true"></div>
      <div class="legend">
        <div v-for="(c,i) in categories" :key="i">
          <span><i :style="{background:colors[i%colors.length]}"></i>{{c.name}}</span>
          <small>{{(100*c.amountCents/total).toFixed(1)}}%</small>
          <b>{{money(c.amountCents)}}</b>
        </div>
      </div>
    </div>
  </article>
  <article>
    <h2>近四个月收支 <small>（元）</small></h2>
    <div ref="plot" class="plot" aria-hidden="true"></div>
    <details><summary>查看每月金额</summary>
      <div v-for="t in trend" :key="t.date">{{t.date}} · {{t.income===null||t.value===null?'不可用':'收入 '+money(t.income)+' / 支出 '+money(t.value)}}</div>
    </details>
    <slot/>
  </article>
</template>
<style scoped>
article{min-width:0}
.plot{height:220px}
.split{display:flex;flex-wrap:wrap;align-items:center;gap:12px;min-height:220px}
.ring{width:160px;height:160px;margin:auto}
.legend{flex:1 1 180px;min-width:0}
.legend div{display:flex;align-items:center;gap:8px;flex-wrap:wrap;padding:8px 0;font-size:14px}
.legend i{display:inline-block;width:9px;height:9px;border-radius:50%;margin-right:6px}
.legend b{margin-left:auto}
details{font-size:13px;color:#48695e}
summary{color:#126749}
</style>
