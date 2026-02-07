# 会话持久化与模板目录设计约定

## 目标

- 支持默认模板与用户自定义模板共存。
- 支持模板复用创建新会话。
- 支持会话恢复且保持可追溯。

## 核心约定

1. 模板版本不可变  
同一 `assessment_id + version` 与 `prompt_key + version` 的内容一旦入库，不允许覆盖更新。

2. 会话持久化存引用而非重复正文  
会话快照持久化保存 `assessment_version_id`，不重复存整份模板正文。

3. 校验冲突策略  
写入时若发现同 ID+版本已存在但 checksum 不一致，直接报错并要求提升版本号。

4. Prompt 与 Assessment 解耦版本  
`assessment_versions` 通过 `prompt_version_id` 关联 prompt 版本，保证同一测评版本绑定固定 prompt 版本。

5. 系统模板导入策略  
系统模板文件随程序发布。程序启动时执行幂等 seed：
- 不存在则插入
- 存在且 checksum 一致则跳过
- 存在但 checksum 不一致则失败

## 范围边界

- 本阶段实现模板目录（schema、seed、查询、创建用户模板）与 Prompt 按版本定位能力。
- 会话运行时完整恢复与 `SessionPlan` 版本引用改造在后续阶段继续实现。
