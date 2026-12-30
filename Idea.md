> 版本：v0.4（2026-12-27）

在经历了答辩之后，老师对我们的现有进度做出来反馈，一下是我们做出的相应总结：
首先，可能是因为我们演示视频过长————我们把所有的保底措施也演示了一遍————所以老师认为我们的操作流程比较复杂。所以，我们小组的想法是，现在我们的项目登录是登录邮箱，然后创建角色，一个邮箱只能创建一个角色。我们希望：
1.1 现登录方式现在改为直接通过“学号+密码”登录，然后一个学号和密码只能有一个账号。当账号是第一次注册时，同时抓取教务处的课表并给出按钮“同时导入课表”并默认开启该按钮；否则登录时则不“更新课表“，这样一来省去了用户登录后再次导入课表的步骤。当然现有导入课表的种种功能应该保留。


其次，老师说我们的论坛功能有些”蛇吞象”的感觉，就是这个“实时交流”功能是完全比不上微/Q这类软件的，所以我们也决定将我们的"校园论坛"正式更名为“学习交流角”，他的功能也从那种“实时的回复”变成了一种非实时性的更类似于github那种交流学习资料等内容的一个分享模块。有关我们的这个学习交流角，我们希望：
2.1 学生账号现在由学号决定，在交流区的一切评论均会隐藏学号以确保匿名
2.2 原论坛里的“AI回复学习问答”功能将被修改，更趋向于一种AI辅助的检索，检索我们的数据库中“交流角”相关部分内容，以确保“相似”的“可能”的回答不会被“检索失败”，也就是被“融合”进入搜索框（如果没有搜索框的话，显然需要至少先加搜索框），然后搜索结果除了完全匹配的，也有“相似”的回答，这需要AI的辅助
2.3 原单独模块“问问Genie”功能将修改，由原本更聚焦于个人账号的相关数据检索升级为“问答小助手”，简单来说就是我们接一个api，同时他也能检阅个人的数据库来回答的“下节课什么时候上”这类问题
2.4 由2.3和2.2，我们的“论坛”已经消亡，自然也不再需要AI回复帖子，因此对应的表里的相关字段似乎应当删去，以及对应的“设置”中“AI回复延时”的设置也应当删去，毕竟我们现有的两个ai接入，一个融合于检索，一个融合与Genie问答，这两个都是“实时”的，各用户相独立的，我们唯一需注意的就只是大量用户同时调用ai时的拥堵问题，属于非功能性要求
2.5 原交流区的文字发表功能不变，似乎可以选择上传图片来丰富我们的交流区内容（似乎数据库方面已验证可以）
2.6 原“某个”帖子下的回复都只能回复“楼主”，我们无法选择楼中某层发言进行回复，我们希望的是可以让用户选择楼中某层发言进行回复，表现上来看也就是“楼中楼”的样式，这大概需要我们更改现有数据结构，相当于每条“回复”都可以被回复，楼主初始“评论”相当于是对“根”的回复

且我们的项目总名也决定从Genie变为“一济通”，因为现在的项目名称有点像是一个学习小助手，而我们设计项目的初衷其实正是做一个可以解决大家频繁切换软件/平台的程序，但现在的名字确实容易使人误解，我们希望：
3.1 项目改名
3.2 继续推进项目的移动端开发（形态：PWA 为主，安装到手机主屏幕；Capacitor 套壳为可选，不重写原生双端）
3.3 前端的UI部分需要我们增加一些“个性化”元素让老师明确我们至少是有人为设计的，而不是纯粹的AI做前端导致UI设计不符合用户交互逻辑

经过考虑后，我们决定：
1.1暂时搁置，先不处理1.1，保持现有登录现状（如此，2.1目前的昵称就已经实现了隐藏的功能）
2.2即在原有功能上，实现语义召回（同义词也能搜到）、相似问题合并且如果可以的话附带 AI 生成一段归纳
2.3目前已基本实现
2.4删除帖子的AI回复和2.6的“选帖子回复”都将对现有数据库中的表结构进行重大改动，前者需删掉很多东西（或者直接只删掉前端，我们有限补充后端所缺，等实现了新的“前端”后再把用不到的后端删掉，这样写会不会安全一些），后者需要给帖子新增“指向其他帖子”的字段，也就是帖子的“主码“，如果没有应该还需要再加个帖子id?
2.5优先级最低，应优先考虑其他
3.1待投票，3.2-3.3需稳步推进

---

# 三、重点方案（2.2 / 2.4 / 2.6）

> 以下按"能直接开工"的粒度写：目标、现状、改动点、验收、风险。建议顺序：2.4 阶段一（止血）→ 2.2 第一步 → 2.6 → 2.2 第二步 → 2.4 阶段三（清理）。

## 2.2 AI 辅助检索

### 目标
交流角支持全局搜索；同义词也能召回；相似问题折叠合并；可选 AI 归纳（标注生成、附引用）。

### 现状
搜索已有，但只在单个板块内、且必须已选课才能搜（`BoardService.SearchPostsAsync`，BR6），匹配方式是标题/正文 `Contains`。

### 第一步（不引入新基础设施）
- 新增全局搜索接口 `GET /api/community/search?q=&zone=&courseTag=&page=&pageSize=`，可见性规则与交流角一致；原板块内搜索保留。
- 召回：同义词表扩展（作业/DDL/截止、考试/测验、高数/高等数学……）+ 课程标签 + 标题权重高于正文。先用 `LIKE ... OR`，效果不够再考虑 FTS5。
- 相似合并：按标题字符 n-gram 相似度聚类，阈值可配（如 0.75），组内展示主帖 + "另有 N 条相似讨论"；每条仍可点开，不做数据层合并。
- AI 归纳：用户点击才生成；输入 TopN 标题+摘要；输出 `{summary, citations:[postId]}`；默认折叠、标注"AI 生成"、附帖子编号；结果缓存，计入每日额度。

### 第二步（可选，答辩后）
帖子写入 embedding，pgvector 混合排序（关键词 + 余弦）。代码已随 PR #46 支持 pgvector（`pgvector/pgvector:pg16` 镜像、`backend/pgvector/init.sql` 建 `genie_post_embeddings` 表），但默认配置未启用：`UseTeamDatabase=false`、`Genie:Vector:Enabled=false`，本机开发库仍是 SQLite。启用需同时连 PostgreSQL、打开向量检索并配置 embedding 模型（`Genie:Model:ApiKey` + `EmbeddingDeployment`）。这属于独立的基础设施改造，不与第一步绑定。

### 验收
准备 10 组同义查询用例（如"DDL"能搜到"作业截止"），命中率≥8/10；无结果率下降；P95 延迟达标；AI 归纳引用全部来自真实帖子；相似分组不丢帖子。

### 风险
中文同义词覆盖不全；阈值过低误合并；归纳成本——用"点击才生成 + 缓存"控制。

## 2.4 下线帖子 AI 回复

### 结论
"只删前端"比直接删字段安全，但不完整：AI 回复由后台任务生成（发帖后调度 `GenieAgentJob`，另有循环任务 `genie-agent-sweep`），前端藏了，后台照样写评论、扣额度、进审核队列。

### 三段式
| 阶段 | 做什么 | 产出 |
|---|---|---|
| 一、停生成 | 新增总开关 `Genie:Agent:Enabled=false`，在发帖调度点和 `GenieAgentSweepJob` 入口判断；清空已排队的 `Post.AiReplyDueAt`；循环任务保留但方法内直接 return | 不再产生新 AI 评论 |
| 二、摘前端 | 帖子详情不再渲染 AI 评论/徽标；设置页去掉"默认允许 AI 回复 / 等待时间"，保留模型来源（Genie 问答还要用）；管理端 AI 复核/统计入口隐藏或标"已停用" | 界面与产品定位一致 |
| 三、删后端 | 单独 PR + 迁移：删 `Post.AiReply*`、`Comment` 的 AI 字段、`GenieAgentJob`/Sweep/Feedback/Stats、相关测试与 DTO；EF 生成迁移（SQLite 删列会重建表，先备份） | 代码与库结构干净 |

### 关键边界
- 历史 AI 评论保留、标记为历史数据，不物理删。
- `GenieChatModelClient` 与 `ExternalGenieAnswerGenerator` 的静态 `Instructions/Input/Parse` 保留（问答小助手复用），只下线 Agent 那套。
- 同步 SRS / README / PPT：写成"AI 不再自动代答帖子，转为检索增强 + 问答助手"，并说明砍掉原因，避免与原创新点矛盾。

### 验收
开关关闭后无新增 AI 评论；额度不再因帖子增长；设置页无延时项；`dotnet test` 全绿；迁移可回滚。

## 2.6 楼中楼

### 数据模型
注意：改的是 Comment，不是 Post（Post 已有主键 Id）。

- `ParentId: Guid?`：楼层根评论；根评论为 null。
- `ReplyToCommentId: Guid?`：具体回复的那条评论，用于显示"回复 @某某"。
- 对"楼中楼"再回复：`ParentId = 根评论.Id`，`ReplyToCommentId = 被回复评论.Id`，只做两层，避免无限缩进。
- 索引 `(PostId, ParentId, CreatedAt)`；存量评论 `ParentId=null` 即根评论，天然兼容。

### 接口与规则
- `POST /api/posts/{postId}/comments` 增加可选 `parentCommentId`，校验同帖、父评论存在、层级规则。
- 返回结构改为分组 `{ roots: [ { ..., replies: [...] } ] }`；根评论分页，每页带上回复（回复过多用"查看更多"）。
- 删除：父评论软删，子评论保留并显示"该评论已删除"。
- 计数：帖子评论数含回复。

### 前端
每条评论都有"回复"按钮，回复框内联并带 @昵称；回复超过 3 条折叠；删除后子评论占位展示；补交互测试（回复楼中楼、删父评论、分页）。

### 验收
回复某层后出现在正确根评论下并显示 @；第三层不产生新缩进层级；删父评论后子评论仍在；评论数正确；分页稳定。

---

## 接口契约（临时，供 2.2 / 2.4 / 2.6 的 issue 共用）

> 约定：除 `ai-preference` 沿用现有 PascalCase 外，其余字段为 camelCase；均需 `Authorization: Bearer <token>`。标记：`[现有]` 不改、`[新增]`、`[改]` 兼容性调整、`[停用]` 保留但不再生效。

### 2.2 搜索接口

**GET `/api/community/search`** `[新增]`

Query：

| 参数 | 必填 | 说明 |
|---|---|---|
| `q` | 是 | 关键词，去空格后 1–50 字，否则 400 |
| `courseTag` | 否 | 课程标签名或课程号 |
| `zone` | 否 | `QnA` / `Casual` |
| `limit` | 否 | 1–30，默认 20 |

Response 200：

```json
{
  "query": "依赖倒置",
  "summary": "这 3 条讨论主要在讲高层模块依赖抽象接口……",
  "summaryPostCount": 3,
  "items": [
    {
      "postId": "0f0b...",
      "title": "依赖倒置原则是什么",
      "excerpt": "高层模块不依赖低层模块……",
      "authorNickname": "同学A",
      "boardName": "软件工程",
      "courseTags": ["软件工程"],
      "createdAt": "2026-12-24T10:00:00+08:00",
      "matchType": "Exact",
      "similarity": null,
      "url": "/posts/0f0b..."
    }
  ]
}
```

规则：

- `items` 顺序：`matchType=Exact` 全部在前，`Similar` 在后；组内按 `createdAt` 倒序。
- `matchType` 只有 `Exact` / `Similar` 两种；`Similar` 才给 `similarity`（0–1）。
- `summary` 仅在结果 ≥2 且模型可用时返回；模型关闭、失败或结果 <2 时为 `null`，`summaryPostCount` 为参与总结的条数。
- `summary` 只能基于返回的 `items` 归纳，不引入新事实；前端固定显示“AI 总结”标识。
- 相似匹配 MVP 用“标题/正文模糊 + 同义词 + 课程标签”，不要求 embedding。
- 可见范围与现有 feed 一致：用户无权查看的帖子不返回；无结果返回 200 + `items: []`。
- 现有 `GET /api/posts?boardId=&search=` 保持不变，不删除。

### 2.4 停用帖子 AI 回复

**配置** `Genie:Agent:Enabled` `[新增]`

- 为 `false` 时：发帖不再调度 `GenieAgentJob`，`genie-agent-sweep` 直接返回，不写 `AiReplyDueAt`。

**GET `/api/users/me/ai-preference`** `[改]`

- 保留现有字段；新增 `AgentEnabled: bool`（阶段一恒为 `false`）。
- 前端只依据 `AgentEnabled` 决定是否展示 AI 回复相关设置；其余旧字段保留兼容。

**PUT `/api/users/me/ai-preference`** `[改]`

- `AiReplyDefaultEnabled`、`AiReplyDelayMinutes` 改为可选；前端阶段一只发送 `AiProvider`。
- 旧字段仍接受但不生效，避免旧客户端 400。

**POST `/api/posts`** `[改]`

- `AiReplyEnabled`、`AiReplyDelayMinutes` 保留但忽略，不再影响调度。

**GET `/api/posts/{postId}`** `[改]`

- `aiReplyEnabled` / `aiReplyDelayMinutes` / `aiReplyDueAt` / `aiReplyState` / `aiReplySkipReason` 字段保留，前端不再渲染。
- `comments` 不再新增 `authorType=Ai` / `Guidance` 的评论；历史评论保留并可见，具体隐藏策略由 2.4 阶段二决定。

**管理端** `[改]`

- AI 复核队列、AI 统计入口隐藏或标注“已停用”；接口保留，不删除。

### 2.6 楼中楼

**POST `/api/posts/{postId}/comments`** `[改]`

```json
{ "content": "同意，补充一点……", "parentCommentId": "可选，uuid" }
```

- `parentCommentId` 省略或 null：根评论。
- 指定时：必须存在且属于同一帖子，否则 400。
- 回复一条回复时，后端归一化为 `parentId = 根评论Id`、`replyToCommentId = 目标评论Id`，最多两层。
- Response 为下面的 `CommentResponse`。

**CommentResponse** `[改]`

```json
{
  "id": "uuid",
  "authorNickname": "同学B",
  "content": "……",
  "createdAt": "2026-12-24T10:00:00+08:00",
  "authorType": "Human",
  "parentCommentId": null,
  "replyToCommentId": null,
  "replyToNickname": null,
  "isDeleted": false
}
```

- 根评论：`parentCommentId=null`；回复：`parentCommentId=根评论Id`。
- `replyToNickname` 用于显示“回复 @某某”，由后端按 `replyToCommentId` 解析。
- 旧字段（`isAIAnswer`、`confidence`、`reviewStatus`、`aiSources` 等）在 2.4 阶段二再删，本期保留。

**GET `/api/posts/{postId}`** `[改]`

- `comments` 返回扁平列表（根评论 + 回复，按 `createdAt` 升序），带上新增字段；前端按 `parentCommentId` 分组渲染。
- 本期不新增评论分页，保持“全量返回”；`replyCount` 包含根评论与回复。

**DELETE `/api/posts/comments/{commentId}`** `[改]`

- 改为软删：`isDeleted=true`，保留子回复并显示“该评论已删除”；成功仍返回 204。
- 越权 403，不存在 404。

### 错误码约定

| 场景 | 状态码 |
|---|---|
| 参数非法（q 超长、parentCommentId 跨帖/不存在、content 为空） | 400 |
| 未登录或 token 失效 | 401 |
| 删除他人评论、无权访问板块 | 403 |
| 帖子/评论不存在 | 404 |