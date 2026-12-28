"""Build a fresh four-month showcase using the real offline HTTP API."""
import csv
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from urllib.request import Request, build_opener, ProxyHandler

ROOT = Path(__file__).resolve().parents[1]
BACK = ROOT / "backend"
DLL = BACK / "bin/Release/net10.0/SmartLedger.Api.dll"
TARGET = BACK / "data/showcase.db"
http = build_opener(ProxyHandler({}))

# Values are cents, ordered September through December.
COMMON = [
    (2, "公寓房租", [168000,168000,168000,168000], True),
    (4, "地铁月票", [12800,15600,9700,13500], False),
    (5, "社区超市", [21860,28900,17680,34560], True),
    (7, "咖啡与早餐", [2250,3200,1880,2450], False),
    (10, "家庭电费", [18530,12650,9280,14730], True),
    (12, "高铁出行", [23500,68800,11500,33200], False),
    (14, "周末电影", [7600,12800,8900,11200], False),
    (16, "园区食堂充值", [52000,38000,58000,46000], False),
    (18, "京东日用品", [18900,25700,84600,26900], True),
    (20, "社区药房", [4560,7600,12350,6890], False),
    (22, "湖畔餐厅", [28800,45600,19700,32800], True),
    (23, "淘宝换季服饰", [12900,34600,47900,21800], False),
    (24, "好友晚餐", [16800,24600,15200,27900], False),
    (25, "月度奖金", [80000,20000,120000,155000], False),
]
OTHER = [
    (1, "月度工资", [520000,510000,550000,535000], False),
    (3, "家庭水费", [5400,6600,5800,7100], True),
    (6, "公交充值", [9600,7800,11200,10000], False),
    (11, "生鲜超市", [32850,46900,38200,41500], True),
    (15, "公司食堂", [38000,42000,45000,39500], False),
    (17, "电影套票", [11900,8800,13800,9500], True),
    (19, "京东图书", [16300,11900,25800,9700], False),
    (21, "家庭晚餐", [19700,32500,24600,31900], True),
    (26, "兼职奖金", [38000,68000,24000,50000], True),
]

def api(path, token='', body=None, method=None):
    headers = {'Authorization':'Bearer '+token}
    if isinstance(body,bytes):
        headers['Content-Type']='multipart/form-data; boundary=SLdemo'
    elif body is not None:
        headers['Content-Type']='application/json'
        body=json.dumps(body).encode()
    with http.open(Request(base+'/api/'+path,body,headers,method=method),timeout=15) as r:
        return json.load(r)

def check(condition):
    if not condition:
        raise ValueError('Showcase validation failed')

def seed():
    family={}
    tokens={}
    for user,plan in [('admin',COMMON),('member',OTHER)]:
        token=api('auth/login',body=dict(username=user,password='Demo123!'))['token']
        tokens[user]=token
        account=api('accounts',token)[0]['id']
        for i in range(4):
            month=f'2026-{i+9:02}'
            records=[(day,name,amount[i],shared) for day,name,amount,shared in plan]
            if user=='admin' and i<3:
                records.append((1,'工资到账',[600000,620000,600000][i],False))
            if user=='admin' and i==3:
                records.append((26,'南街小铺',3950,False))
            buf=io.StringIO()
            w=csv.writer(buf)
            w.writerow(['date','description','amount','direction'])
            share=set()
            for day,name,cents,shared in records:
                direction='income' if '工资' in name or '奖金' in name else 'expense'
                w.writerow([f'{month}-{day:02}',name,f'{cents//100}.{cents%100:02}',direction])
                if shared:
                    share.add(name)
            payload=(f'--SLdemo\r\nContent-Disposition: form-data; name="accountId"\r\n\r\n{account}\r\n'
                     f'--SLdemo\r\nContent-Disposition: form-data; name="file"; filename="demo.csv"\r\n'
                     f'Content-Type: text/csv\r\n\r\n{buf.getvalue()}\r\n--SLdemo--\r\n').encode()
            batch=api('imports/preview',token,payload)
            check(not batch['errors'] and not any(r['duplicate'] for r in batch['rows']))
            result=api('imports/'+batch['importId']+'/confirm',token,dict(keepRowIds=[r['rowId'] for r in batch['rows']]))
            check(result['importedCount']==len(records) and result['uncategorizedCount']==int(user=='admin' and i==3))
            query='?scope=personal&month='+month
            rows=api('transactions'+query,token)['rows']
            for r in rows:
                if r['description'] in share:
                    api('transactions/'+r['id']+'/visibility',token,dict(visibility='family'),'PATCH')
                    r['visibility']='family'
                if r['visibility']=='family':
                    family.setdefault(month,[]).append(r)
            limit=([510000,460000,540000,500000] if user=='admin' else [220000]*4)[i]
            api('budgets/personal/'+month,token,dict(limitCents=limit,thresholdPercent=80),'PUT')
            verify(token,user,query,rows)
    for month,rows in family.items():
        api('budgets/family/'+month,tokens['admin'],dict(limitCents=420000,thresholdPercent=80),'PUT')
        for token in tokens.values():
            query='?scope=family&month='+month
            check({r['id'] for r in api('transactions'+query,token)['rows']}=={r['id'] for r in rows})
            verify(token,'family',query,rows)

def verify(token,label,query,rows):
    s=api('reports/summary'+query,token)
    b=api('budgets'+query,token)
    income,expense=[sum(r['amountCents'] for r in rows if r['direction']==d) for d in ('income','expense')]
    check((income,expense,income-expense)==(s['incomeCents'],s['expenseCents'],s['balanceCents']))
    check(expense==b['usedCents']==sum(c['amountCents'] for c in s['categoryBreakdown']))
    check(b['warning']==(expense*100>=b['limitCents']*b['thresholdPercent']))
    print(label,s['month'],len(rows),income,expense,b['warning'])

if __name__=='__main__':
    if sys.argv[1:]==['run']:
        if not TARGET.exists():
            raise SystemExit('Generate showcase.db first.')
        os.chdir(BACK)
        os.environ.update(LEDGER_DB=str(TARGET),ASPNETCORE_URLS='http://127.0.0.1:5098',DEEPSEEK_API_KEY='')
        os.execvp('dotnet',['dotnet','bin/Release/net10.0/SmartLedger.Api.dll'])
    if TARGET.exists():
        raise SystemExit('showcase.db already exists. No changes made.')
    TARGET.parent.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=TARGET.parent) as folder:
        db=Path(folder)/'demo.db'
        env=dict(os.environ,LEDGER_DB=str(db),ASPNETCORE_URLS='http://127.0.0.1:0',
                 DEEPSEEK_API_KEY='',Logging__LogLevel__Default='Warning')
        env['Logging__LogLevel__Microsoft.Hosting.Lifetime']='Information'
        proc=subprocess.Popen(['dotnet',str(DLL)],cwd=BACK,env=env,stdout=subprocess.PIPE,text=True,encoding='utf8',errors='replace')
        try:
            for line in proc.stdout:
                if 'Now listening on:' in line:
                    base=line.split()[-1]
                    break
            else:
                raise RuntimeError('API startup failed')
            seed()
            import sqlite3
            from contextlib import closing
            with closing(sqlite3.connect(db)) as src, closing(sqlite3.connect(Path(folder)/'ready.db')) as dest:
                src.backup(dest)
                check(dest.execute('pragma integrity_check').fetchone()[0]=='ok')
        finally:
            proc.terminate()
            proc.wait(timeout=10)
        with (Path(folder)/'ready.db').open('rb') as source, TARGET.open('xb') as output:
            shutil.copyfileobj(source,output)
