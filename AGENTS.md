# SmartLedger 协作说明

- 修改前先核对 Part II 最终设计、双人开发共识和已有实现。前端在 frontend，后端在 backend。跨模块修改先沟通。
- API 以 docs/openapi.json 和实际 DTO 为准。接口变更后重新导出规范，同步共享 Apifox 并通知协作者。
- 金额使用整数分，日期 YYYY-MM-DD，月份 YYYY-MM。服务端决定身份、家庭权限与统计范围。模型密钥仅放后端环境，禁止提交密钥、账本、缓存和本地配置。
- 前端在 frontend 运行 npm run build，再用独立演示库验证相关页面。后端在仓库根目录运行 README 中的离线测试。区分真实模型、模拟和本地规则结果。
- 将关键决策、失败、修复、验证及尚未验证的内容写入 docs/AI_DEVELOPMENT_LOG.md。
