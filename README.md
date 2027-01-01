# SmartLedger · 家庭简账

Assignment 3 的本地 Web 原型。使用 Vue 3、TypeScript、ASP.NET Core 10、EF Core SQLite，可选 DeepSeek。此分支提供 19 个 HTTP 操作（18 条路径）、演示账本、测试和八个前端页面。

## 快速启动

安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，在仓库根目录执行以下命令。第一次运行需要联网还原 NuGet 包。

```sh
dotnet run --project backend
```

macOS 和 Linux 也可使用 `./scripts/dotnet.sh run --project backend`。脚本优先使用仓库本地的 `.dotnet/`，其他情况使用系统 SDK。SDK 不随仓库提交。

- 服务默认监听 `http://127.0.0.1:5080`。部分 Mac 的 5000 端口已被系统占用。前端 Vite 可将 `/api` 代理到 5080，或从 `http://localhost:5173` 和 `http://127.0.0.1:5173` 直接请求。
- [运行中的 OpenAPI](http://127.0.0.1:5080/openapi/v1.json) 与 [可导入的规范文件](docs/openapi.json) 使用相同结构。根路径没有网页。
- 启动时自动在 `backend/data/smartledger.db` 建表、填充种子。设置 `LEDGER_DB` 可另指定路径，相对路径以 backend 为基准。需要新账本时指定一个不存在的新文件。分类来源与家庭邀请升级会保留原账本，备份方法见下文。
- DB Browser for SQLite 可只读打开该文件核对 Transactions 和 Budgets。运行服务不依赖 DB Browser 或 Apifox。

## 启动前端

先保持后端在 5080 运行。第二个终端从仓库根目录执行以下命令，已用 Node.js 24.18.1 和 npm 11.16.0 验证。首次安装或锁文件更新时执行 npm ci。

~~~sh
cd frontend
npm ci
npm run dev
~~~

打开 http://127.0.0.1:5173 ，Vite 将 /api 代理到后端。当前支持注册、登录、邀请家人、月份选择、个人与家庭概览、支出分类及趋势、个人预算设置与用量、家庭协作与家庭预算、CSV 上传预览与确认导入、交易搜索与筛选、分类修正、共享设置、AI 财务助手和退出。问答默认使用页面选中的月份，范围默认个人。离开助手页面后清空对话，同标签页刷新通过 /auth/me 验证并恢复登录，退出或令牌失效后需重新登录。在 frontend 运行 npm run build 做类型检查与生产构建。

## 注册与邀请家人

1. 在登录页点 **注册并设置家庭**，填写用户名、昵称和密码，选择 **创建家庭**。注册后会自动登录，进入 **家庭协作**。新建家庭的用户是管理员，默认家庭名为“昵称的家”。每个新账号都有独立的“日常账户”，没有演示交易或默认预算。
2. 管理员在 **家庭协作 → 邀请家人** 生成并复制邀请码，私下发给一位家人。每个家庭同时只有一个有效码，8 位、24 小时内有效、限用一次。发错时可撤销。复制受浏览器限制时，可手动复制选中的码。
3. 家人在另一个浏览器或无痕窗口进入注册页，选择 **使用邀请码** 并注册，以普通成员身份加入。管理员点 **刷新成员** 核对名单，邀请下一位时重新生成。成员只能查看家庭预算，个人交易需本人主动共享才对家庭可见。
4. 已有账号可在 **家庭协作 → 已有邀请码？加入其他家庭** 输入邀请码。每人只属于一个家庭，仅无共享交易、无家庭预算的单人家庭管理员可切换。确认后原空家庭及其邀请码失效，个人账户、交易和预算保留。预置演示家庭有两人，不能用来演示此切换。

接口以 [OpenAPI 文件](docs/openapi.json) 和实际响应为准。注册和登录无需令牌，其余接口需要 Bearer 令牌。

| 请求 | 用法 |
| --- | --- |
| `POST /api/auth/register` | 必填 `username`（3–32 位英文字母、数字或下划线，忽略大小写）、`name`（昵称 1–20 字）、`password`（8–128 位）。创建家庭可选传 `familyName`（最多 24 字），加入家庭只传 `inviteCode` 作为家庭选项。返回与登录相同的 `{token,user}`。 |
| `POST /api/family/invitations` | 管理员生成邀请码，旧码随即失效。返回 `{id,code,expiresUtc}`。 |
| `GET /api/family/invitations` | 管理员获取有效码，数组长度为 0 或 1。 |
| `DELETE /api/family/invitations/{id}` | 管理员撤销本家庭的邀请码。 |
| `POST /api/family/join` | 传 `{"inviteCode":"<8 位邀请码>"}`。返回更新后的用户信息，现有令牌继续有效。 |

用户名重复或已有家庭数据阻止切换时返回 409，邀请码无效、过期或已用时返回 400。注册或加入失败不会核销有效邀请码。

## 前端联调

两个合成账号的演示密码均为 `Demo123!`，仅限本机原型。选择 **2026 年 12 月** 查看固定数据。

| 用户名 | 角色 | 个人收入 | 个人支出 | 家庭共享支出 |
| --- | --- | ---: | ---: | ---: |
| admin | 管理员 | 6000 元 | 138 元 | 188 元 |
| member | 普通成员 | 0 元 | 73 元 | 188 元 |

1. 前端直接对照 `docs/openapi.json` 联调，后端地址为 `http://127.0.0.1:5080`。后端更新后可用 `curl -fsS http://127.0.0.1:5080/openapi/v1.json -o docs/openapi.json` 重新导出。
2. 请求 `POST /api/auth/login`，JSON 为 `{"username":"admin","password":"Demo123!"}`。后续携带 `Authorization: Bearer <token>`。令牌 8 小时后或进程重启时失效。
3. `GET /api/accounts` 和 `GET /api/categories` 返回数组，使用返回的 GUID。交易列表返回 `{rows}`。按 `month=2026-12&scope=personal` 或 `scope=family` 查询。个人含本人分享的交易，家庭只含明确共享给当前家庭的交易。仅记录所有者可改分类和可见性。金额单位为整数分。
4. 使用 [demo.csv](samples/demo.csv) 和个人 accountId 以 multipart 上传。支持微信另存的 UTF-8 CSV 和支付宝 CSV（含 GB18030），自动定位表头。自定义 CSV 表头为 `date,description,amount,direction`，UTF-8，金额以元计，非负且最多两位小数，单批上限 1 MiB、500 行。预览只存批次，rows 含可选行，errors 含无效行。只比对本账户已入账记录，不在文件内互相判重。微信和支付宝按平台和交易订单号匹配，旧账及缺少可靠订单号的记录无法回溯匹配。标准 CSV 按日期、描述、金额、方向比对无订单号的历史记录。首次从干净库确认可传 `{"keepRowIds":[2,3,4,5,6]}`，手动跳过第 7 行和已入账的第 8 行。skippedCount 只计未选有效行。重复确认返回 409。
5. 交易默认私有。手动选类别时要匹配收支方向，传 `{"categoryId":null}` 恢复待分类。预算为月度总额，未设置时 limitCents 和 remainingCents 为 null。分类汇总仅含支出。演示家庭预算默认 200 元，预警线 80%，初始已用 94%。成员写家庭预算返回 403。
6. 请求 `POST /api/ai/chat`，例如 `{"question":"2026年12月家庭餐饮支出是多少？"}`。初始结果为 120 元。只读查询支持单月总收入、总支出、结余和类别支出。范围默认个人，“本月”按服务器本地时间解析。status 为 ok、degraded、clarify 或 unsupported。界面应展示降级说明，result 为空时不显示金额。

## 旧库升级与分类来源

首次升级前请停服并关闭数据库工具，把 `backend/data/` 整个目录复制到仓库外备份。使用自定义路径时，备份 `LEDGER_DB` 指定的文件和同名的 `-wal`、`-shm` 等附属文件（如有）。新版启动时自动在同一事务内给旧库补齐 `Transactions.CategorySource` 和 `Imports.ResultJson` 两个可空文本列，并创建 `Invitations` 表及家庭和邀请码的唯一索引。重复启动不会重复建表或加列，无需删除原库。回退时停服，先移走升级后的库和附属文件，再用备份恢复并启动原版本。

在初始 admin 账本关闭模型，上传 `samples/demo.csv`，选择行 2 至 6。`POST /api/imports/{id}/confirm` 的响应示例如下。

```json
{
  "importedCount": 5,
  "skippedCount": 2,
  "uncategorizedCount": 1,
  "aiStatus": "disabled",
  "ruleClassifiedCount": 4,
  "aiClassifiedCount": 0
}
```

三种分类数量之和等于 importedCount。模型返回空类别、无效类别、方向不匹配或超出每批 20 条未命中行上限的交易计入待分类。aiStatus 仍表示批次模型状态。确认结果与交易一并提交，后续人工操作不会改写该快照。历史批次没有快照，重复确认仍返回 409。

`GET /api/transactions` 的每行及修改分类、可见性的响应都含 categorySource。规则命中为 `rules`，模型补齐为 `deepseek`，人工指定为 `manual`，没有类别为 `uncategorized`，有类别但来源不明的历史记录或种子为 `unknown`。重复提示仍按账户先查账本、再按文件顺序比较。初次预览第 7 行与第 2 行相同，第 8 行匹配账本；导入后再次预览时，第 2、7 行都标为重复。

## 可选模型

默认关闭。仅在后端进程设置 `DEEPSEEK_API_KEY`，可通过 `DEEPSEEK_MODEL` 覆盖默认模型 `deepseek-flash`。参见 [DeepSeek API](https://api-docs.deepseek.com/)。`.env.example` 仅为变量示例，程序不会自动读取 .env。不要把密钥提交到仓库或放到前端。

在 macOS 终端中，也可以在仓库根目录用以下命令配置和检查。密钥在提示出现后粘贴，终端不回显。脚本将明文密钥保存到 Git 已忽略的 `.env.local`，文件权限为 600。请勿将此文件打包分享。

```sh
python3 scripts/deepseek.py setup
python3 scripts/deepseek.py check
```

check 只检查本地配置。先构建后端，再用 `python3 scripts/deepseek.py run` 启动启用模型的服务，或用 `python3 scripts/deepseek.py test` 在临时库运行真实对照组并保存到 `live-results.json`。这两个命令优先读取 `.env.local`，普通 `dotnet run` 不会读取该文件。重新执行 setup 可以更换密钥。

配置密钥后会向第三方发送提问原文和候选条件，以及每批最多 20 条规则未命中的行号、描述与方向。请仅用合成数据，模型调用可能计费。模型无数据库访问能力，后端校验参数并从与报表相同的权限范围计算金额。8 秒超时，异常时尝试本地解析，无法判断则提示澄清。分类失败保留待分类。

## 测试与范围

```sh
dotnet build backend
python3 tests/check.py
dotnet run --project tests
```

HTTP 测试需 Python 3.10+，自动启动随机回环端口和临时数据库，默认移除模型密钥。Windows 可用 `python`。仅当明确要用合成数据进行真实模型对照时，配置密钥后运行 `python3 tests/check.py --live --save live-results.json`。该命令记录实际输出，需另行检查模型命中和降级状态。详见 [实验记录](docs/POC.md) 与 [开发记录](docs/AI_DEVELOPMENT_LOG.md)。

已用 setup 保存密钥时，在构建后执行以下三步。第二步会产生真实 API 请求。若问答全部降级或分类未使用模型，比较程序会提示证据不足。问答延迟按 9 个单月问题的端到端时间计算，另外 4 个澄清或拒绝用例单列。

```sh
python3 tests/check.py --save offline-results.json
python3 scripts/deepseek.py test
python3 tests/compare.py
```

本地教学演示采用单进程内存令牌、SQLite 和预置演示家庭。邀请码由管理员手动转发，库内可读取当前邀请码，请妥善保管数据库及备份。未覆盖短信或邮件发送、退出或解散多人家庭、生产部署、生产并发、银行接入、支付、分摊或推送。请勿公开暴露演示服务。

## 独立四个月演示库

从项目根目录执行以下命令。先按上文安装前端依赖。生成器使用临时本地服务和合成 CSV，已有 showcase.db 时拒绝覆盖。

~~~powershell
dotnet build backend -c Release
npm.cmd --prefix frontend run build
python -X utf8 scripts/showcase.py
python scripts/showcase.py run
~~~

另开终端进入 frontend 执行 node showcase.mjs，访问 http://127.0.0.1:5198 。后端为 5098，账本为 backend/data/showcase.db，使用相同演示账号，禁用外部模型。后续启动只需最后的 run 命令及 node showcase.mjs。两终端分别 Ctrl+C 停止。演示前可在停服后备份该库。不要与默认测试数据混用。

管理员 2026 年 9 月低于预警线，10 月超支，12 月支出 4576.80 元，家庭共享支出 3857.90 元。可修正 12 月南街小铺的待分类记录，并切换成员核对私有交易隔离。
