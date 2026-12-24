import { useState, type FormEvent } from 'react';
import { useMutation } from '@tanstack/react-query';
import { genieApi } from '../../api/genie';
import type { GenieQueryResponse } from '../../api/types';
import { Badge } from '../../shared/components/Badges';
import { Button } from '../../shared/components/Button';
import { FormField, TextArea } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { ErrorState, InlineError, LoadingState } from '../../shared/components/States';
import { formatDateTime } from '../../shared/lib/datetime';
import { GENIE_ANSWER_TYPE_LABELS, GENIE_INTENT_LABELS } from '../../shared/lib/labels';
import styles from './genie.module.css';

const EXAMPLES = [
  '我下节课是什么？',
  '这周有什么作业？',
  '周三到周五，数据库和高数有什么作业？',
  '第 3 教学周周三有什么课？',
  '数据库考试什么时候？',
  '最近有哪些讲座？',
  '数据库在哪上课？',
  '什么是依赖倒置？',
];

function safeUrl(value: string | null): string | null {
  if (!value) return null;
  try {
    const url = new URL(value);
    return url.protocol === 'http:' || url.protocol === 'https:' ? url.toString() : null;
  } catch {
    return null;
  }
}

export function GeniePage() {
  const [question, setQuestion] = useState('');
  const [result, setResult] = useState<GenieQueryResponse | null>(null);
  const [liked, setLiked] = useState<boolean | null>(null);
  const [feedbackError, setFeedbackError] = useState<unknown>(null);

  const query = useMutation({
    mutationFn: (text: string) => genieApi.query(text),
    onSuccess: (data) => {
      setResult(data);
      setLiked(null);
      setFeedbackError(null);
    },
  });

  const feedback = useMutation({
    mutationFn: ({ logId, value }: { logId: string; value: boolean }) => genieApi.feedback(logId, value),
    onSuccess: (_data, variables) => {
      setLiked(variables.value);
      setFeedbackError(null);
    },
    onError: (error) => setFeedbackError(error),
  });

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const trimmed = question.trim();
    if (!trimmed || query.isPending) return;
    setResult(null);
    query.mutate(trimmed);
  }

  const answerTone =
    result?.answerType === 'Concept' || result?.answerType === 'General'
      ? styles.concept
      : result?.answerType === 'Refused'
        ? styles.refused
        : '';

  return (
    <div className="page">
      <PageHeader
        title="Genie"
        subtitle="事实类问题查数据库并附来源；概念问题展示同学分享的建议性回答；超出范围的问题给出通用建议。"
        backTo="/home"
        backLabel="返回首页"
      />

      <form className="card stack" onSubmit={handleSubmit} noValidate>
        <FormField
          label="问点什么"
          htmlFor="genie-question"
          required
          hint="最多 2000 字符；查询会带上 tzOffsetMinutes=480（Asia/Shanghai）"
        >
          <TextArea
            id="genie-question"
            maxLength={2000}
            value={question}
            onChange={(event) => setQuestion(event.target.value)}
            placeholder="例如：这周有什么作业？"
          />
        </FormField>
        <div className={styles.examples} aria-label="示例问题">
          {EXAMPLES.map((example) => (
            <button key={example} type="button" className={styles.example} onClick={() => setQuestion(example)}>
              {example}
            </button>
          ))}
        </div>
        <div className="row">
          <Button type="submit" loading={query.isPending} disabled={!question.trim()}>
            {query.isPending ? '查询中…' : '询问 Genie'}
          </Button>
          <span className="small muted">Genie 优先使用校园数据回答；超出范围的问题会给出通用建议，不生成无依据的校园事实。</span>
        </div>
      </form>

      {query.isPending ? <LoadingState label="Genie 正在检索…" /> : null}
      {query.isError ? <ErrorState error={query.error} onRetry={() => void query.mutate(question.trim())} /> : null}

      {result ? (
        <section className={`${styles.answerCard} ${answerTone}`} aria-live="polite">
          <div className={styles.metaRow}>
            <Badge tone={result.answerType === 'Refused' ? 'danger' : result.answerType === 'Concept' ? 'lecture' : 'primary'}>
              {GENIE_ANSWER_TYPE_LABELS[result.answerType]}
            </Badge>
            <span>意图：{GENIE_INTENT_LABELS[result.intent]}</span>
            <span>耗时 {result.responseTimeMs} ms</span>
            {result.confidence != null ? <span>置信度 {(result.confidence * 100).toFixed(0)}%</span> : null}
          </div>

          <p className={styles.answer}>{result.answer}</p>

          {result.answerType === 'Concept' ? (
            <p className="small muted">这是基于同学分享内容的建议性回答，请结合课程资料自行判断。</p>
          ) : null}
          {result.answerType === 'General' ? (
            <p className="small muted">这是模型的通用建议，未使用校园数据；涉及课表、作业和考试请以教务通知为准。</p>
          ) : null}
          {result.answerType === 'Refused' ? (
            <p className="small muted">可以换个问法，或把问题发到学习交流区的「问题讨论」分区。</p>
          ) : null}
          {result.hasUnverifiedSource ? (
            <div className="card card-tight" role="note">
              <strong className="small">包含未经确认的来源</strong>
              <p className="small muted">这些信息来自同学分享或自动导入，请先核实。</p>
            </div>
          ) : null}

          {result.sources.length > 0 ? (
            <div className={styles.sources}>
              <h2 className="section-title">来源</h2>
              {result.sources.map((source, index) => {
                const url = safeUrl(source.sourceUrl);
                return (
                  <div key={`${source.label}-${index}`} className={styles.sourceItem}>
                    <div className="row-between">
                      <span className="strong">{source.label}</span>
                      <Badge tone={source.verified ? 'success' : 'neutral'}>
                        {source.verified ? '已确认' : '未确认'}
                      </Badge>
                    </div>
                    <div className={styles.sourceMeta}>
                      <span>最近核验：{formatDateTime(source.lastVerifiedAt)}</span>
                      {url ? (
                        <a href={url} target="_blank" rel="noreferrer noopener">
                          查看来源
                        </a>
                      ) : source.sourceUrl ? (
                        <span>来源链接不安全，已隐藏</span>
                      ) : null}
                    </div>
                  </div>
                );
              })}
            </div>
          ) : (
            <p className="small muted">本次回答没有附带来源。</p>
          )}

          <div className={styles.feedbackRow}>
            <span className="small muted">这个回答有帮助吗？</span>
            <Button
              size="sm"
              variant={liked === true ? 'primary' : 'secondary'}
              loading={feedback.isPending && feedback.variables?.value === true}
              disabled={liked !== null}
              onClick={() => feedback.mutate({ logId: result.logId, value: true })}
            >
              有用
            </Button>
            <Button
              size="sm"
              variant={liked === false ? 'danger' : 'secondary'}
              loading={feedback.isPending && feedback.variables?.value === false}
              disabled={liked !== null}
              onClick={() => feedback.mutate({ logId: result.logId, value: false })}
            >
              没用
            </Button>
            {liked !== null ? <span className="small muted">已记录反馈，谢谢。</span> : null}
          </div>
          <InlineError error={feedbackError} />
        </section>
      ) : null}
    </div>
  );
}
