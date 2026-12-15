import { useQuery } from '@tanstack/react-query';
import { coursesApi } from '../../api/courses';
import { useState, type FormEvent } from 'react';
import type { TodoPayload, TodoPriority, TodoResponse, TodoStatus, TodoType } from '../../api/types';
import { Button } from '../../shared/components/Button';
import { FormField, Select, TextArea, TextInput } from '../../shared/components/FormField';
import { TODO_PRIORITY_OPTIONS, TODO_TYPE_OPTIONS } from '../../shared/lib/labels';
import { fromDateTimeInputValue, toDateTimeInputValue } from '../../shared/lib/datetime';
import { errorMessage, fieldError } from '../../shared/lib/errors';
import styles from './todos.module.css';

interface TodoFormProps {
  initial?: TodoResponse;
  submitLabel: string;
  submitting: boolean;
  error: unknown;
  onSubmit: (payload: TodoPayload) => void;
  onCancel: () => void;
}

export function TodoForm({ initial, submitLabel, submitting, error, onSubmit, onCancel }: TodoFormProps) {
  const [linked, setLinked] = useState(Boolean(initial?.linkedEnrollmentId));
  const [enrollment, setEnrollment] = useState(initial?.linkedEnrollmentId ?? '');
  const courses = useQuery({queryKey: ['courses'], queryFn: ({signal}) => coursesApi.list(signal), enabled: linked});
  const [type, setType] = useState<TodoType>(initial?.type ?? 'Assignment');
  const [title, setTitle] = useState(initial?.title ?? '');
  const [description, setDescription] = useState(initial?.description ?? '');
  const [startTime, setStartTime] = useState(toDateTimeInputValue(initial?.startTime));
  const [dueTime, setDueTime] = useState(toDateTimeInputValue(initial?.dueTime));
  const [endTime, setEndTime] = useState(toDateTimeInputValue(initial?.endTime));
  const [location, setLocation] = useState(initial?.location ?? '');
  const [priority, setPriority] = useState<TodoPriority>(initial?.priority ?? 'Medium');
  const [status] = useState<TodoStatus>(initial?.status ?? 'Published');
  const [localErrors, setLocalErrors] = useState<Record<string, string>>({});

  function validate(): boolean {
    const next: Record<string, string> = {};
    if (linked && !enrollment) next.link = '请选择关联课程';
    if (!title.trim()) next.title = '请填写标题';
    if (title.trim().length > 200) next.title = '标题最多 200 个字符';
    if (!startTime && !dueTime) next.time = '开始时间与截止时间至少填写一个';
    if (endTime && startTime && new Date(endTime) < new Date(startTime)) next.endTime = '结束时间不能早于开始时间';
    setLocalErrors(next);
    return Object.keys(next).length === 0;
  }

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (submitting) return;
    if (!validate()) return;
    onSubmit({
      type,
      scope: 'Personal',
      title: title.trim(),
      description: description.trim() || null,
      startTime: fromDateTimeInputValue(startTime),
      dueTime: fromDateTimeInputValue(dueTime),
      endTime: fromDateTimeInputValue(endTime),
      location: location.trim() || null,
      priority,
      courseOfferingId: null,
      linkedEnrollmentId: linked ? enrollment : null,
      sourceType: 'Manual',
      ...(initial ? { status } : {}),
    });
  }

  const timeError = localErrors.time ?? fieldError(error, 'dueTime') ?? fieldError(error, 'startTime');

  return (
    <form className={`card stack-lg ${styles.formCard}`} onSubmit={handleSubmit} noValidate>
      {error ? (
        <p className="form-error" role="alert">
          {errorMessage(error)}
        </p>
      ) : null}
      <FormField label="类型" htmlFor="todo-type" required error={fieldError(error, 'type')}>
        <Select id="todo-type" value={type} onChange={(event) => setType(event.target.value as TodoType)}>
          {TODO_TYPE_OPTIONS.map(([value, label]) => (
            <option key={value} value={value}>
              {label}
            </option>
          ))}
        </Select>
      </FormField>

      <label><input type="checkbox" checked={linked} onChange={e => setLinked(e.target.checked)} /> 关联课程</label>
      {linked && <FormField label="选择课程" htmlFor="todo-course" required
        hint="换课或退课时将删除此待办。同一课程调整时间或教室时保留。"
        error={localErrors.link ?? (courses.error ? errorMessage(courses.error) : undefined)}>
        <Select id="todo-course" value={enrollment} onChange={e => setEnrollment(e.target.value)}>
          <option value="">请选择已确认课程</option>
          {courses.data?.filter(c => c.status === 'Confirmed' && c.enrollmentId).map(c =>
            <option key={c.id} value={c.enrollmentId}>{c.code} · {c.name}</option>)}
        </Select>
      </FormField>}
      <FormField label="标题" htmlFor="todo-title" required error={localErrors.title ?? fieldError(error, 'title')}>
        <TextInput
          id="todo-title"
          required
          maxLength={200}
          value={title}
          invalid={Boolean(localErrors.title ?? fieldError(error, 'title'))}
          onChange={(event) => setTitle(event.target.value)}
          placeholder="例如：第三章作业"
        />
      </FormField>

      <FormField label="描述" htmlFor="todo-description" hint="选填，最多 4000 字符" error={fieldError(error, 'description')}>
        <TextArea
          id="todo-description"
          maxLength={4000}
          value={description}
          onChange={(event) => setDescription(event.target.value)}
          placeholder="补充提交方式、页码等"
        />
      </FormField>

      <div className={styles.formGrid}>
        <FormField
          label="开始时间"
          htmlFor="todo-start"
          hint="与截止时间至少填写一个"
          error={fieldError(error, 'startTime')}
        >
          <TextInput
            id="todo-start"
            type="datetime-local"
            value={startTime}
            onChange={(event) => setStartTime(event.target.value)}
          />
        </FormField>
        <FormField label="截止时间" htmlFor="todo-due" hint="按 Asia/Shanghai 提交" error={fieldError(error, 'dueTime')}>
          <TextInput
            id="todo-due"
            type="datetime-local"
            value={dueTime}
            onChange={(event) => setDueTime(event.target.value)}
          />
        </FormField>
        <FormField label="结束时间" htmlFor="todo-end" hint="选填" error={localErrors.endTime ?? fieldError(error, 'endTime')}>
          <TextInput
            id="todo-end"
            type="datetime-local"
            value={endTime}
            invalid={Boolean(localErrors.endTime)}
            onChange={(event) => setEndTime(event.target.value)}
          />
        </FormField>
      </div>
      {timeError && !fieldError(error, 'startTime') && !fieldError(error, 'dueTime') ? (
        <p className="form-error" role="alert">
          {timeError}
        </p>
      ) : null}

      <div className={styles.formGrid}>
        <FormField label="地点" htmlFor="todo-location" hint="选填，最多 200 字符" error={fieldError(error, 'location')}>
          <TextInput
            id="todo-location"
            maxLength={200}
            value={location}
            onChange={(event) => setLocation(event.target.value)}
            placeholder="例如：线上提交 / 教学楼 A101"
          />
        </FormField>
        <FormField label="优先级" htmlFor="todo-priority" required>
          <Select id="todo-priority" value={priority} onChange={(event) => setPriority(event.target.value as TodoPriority)}>
            {TODO_PRIORITY_OPTIONS.map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </Select>
        </FormField>
      </div>

      <p className="small muted">首版仅创建个人待办（scope=Personal，来源=Manual）。</p>

      <div className="row">
        <Button type="submit" loading={submitting}>
          {submitLabel}
        </Button>
        <Button variant="secondary" onClick={onCancel} disabled={submitting}>
          取消
        </Button>
      </div>
    </form>
  );
}
