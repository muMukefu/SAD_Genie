import type { ReactNode } from 'react';
import type { EventScope, PostZone, TodoPriority, TodoStatus, TodoType } from '../../api/types';
import { TODO_PRIORITY_LABELS, TODO_SCOPE_LABELS, TODO_STATUS_LABELS, TODO_TYPE_LABELS, ZONE_LABELS } from '../lib/labels';
import styles from './ui.module.css';

type Tone =
  | 'neutral'
  | 'primary'
  | 'success'
  | 'danger'
  | 'assignment'
  | 'exam'
  | 'lecture'
  | 'defense'
  | 'custom';

const toneClass: Record<Tone, string> = {
  neutral: styles.badgeNeutral,
  primary: styles.badgePrimary,
  success: styles.badgeSuccess,
  danger: styles.badgeDanger,
  assignment: styles.badgeAssignment,
  exam: styles.badgeExam,
  lecture: styles.badgeLecture,
  defense: styles.badgeDefense,
  custom: styles.badgeCustom,
};

export function Badge({ tone = 'neutral', children }: { tone?: Tone; children: ReactNode }) {
  return <span className={[styles.badge, toneClass[tone]].join(' ')}>{children}</span>;
}

const typeTone: Record<TodoType, Tone> = {
  Assignment: 'assignment',
  Exam: 'exam',
  Lecture: 'lecture',
  Defense: 'defense',
  Custom: 'custom',
};

export function TodoTypeBadge({ type }: { type: TodoType }) {
  return <Badge tone={typeTone[type]}>{TODO_TYPE_LABELS[type]}</Badge>;
}

export function TodoStatusBadge({ status }: { status: TodoStatus }) {
  if (status === 'Completed') return <Badge tone="success">{TODO_STATUS_LABELS[status]}</Badge>;
  if (status === 'Cancelled') return <Badge tone="danger">{TODO_STATUS_LABELS[status]}</Badge>;
  if (status === 'Draft') return <Badge tone="neutral">{TODO_STATUS_LABELS[status]}</Badge>;
  return <Badge tone="primary">{TODO_STATUS_LABELS[status]}</Badge>;
}

export function PriorityBadge({ priority }: { priority: TodoPriority }) {
  if (priority === 'High') return <Badge tone="danger">高优先级</Badge>;
  if (priority === 'Low') return <Badge tone="neutral">{TODO_PRIORITY_LABELS[priority]}优先级</Badge>;
  return <Badge tone="neutral">{TODO_PRIORITY_LABELS[priority]}优先级</Badge>;
}

export function ScopeBadge({ scope }: { scope: EventScope }) {
  return <Badge tone="neutral">{TODO_SCOPE_LABELS[scope]}</Badge>;
}

export function ZoneBadge({ zone }: { zone: PostZone }) {
  return <Badge tone={zone === 'Casual' ? 'primary' : 'neutral'}>{ZONE_LABELS[zone]}</Badge>;
}
