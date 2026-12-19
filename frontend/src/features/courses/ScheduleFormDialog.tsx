import { useEffect, useRef, useState, type FormEvent } from 'react';
import type { WeekPattern, WeekScheduleInput } from '../../api/types';
import { Button } from '../../shared/components/Button';
import { FormField, Select, TextInput } from '../../shared/components/FormField';
import { MAX_PERIOD, WEEKDAYS, weekdayLabel } from '../../shared/lib/periods';
import { WEEK_PATTERN_LABELS, parseCustomWeeks } from '../../shared/lib/weeks';
import styles from '../../shared/components/ui.module.css';

interface ScheduleFormDialogProps {
  initial?: WeekScheduleInput;
  courseName?: string;
  onSave: (schedule: WeekScheduleInput) => Promise<void>;
  onClose: () => void;
}

interface FormState {
  dayOfWeek: number;
  startPeriod: number;
  endPeriod: number;
  startWeek: number;
  endWeek: number;
  weekPattern: WeekPattern;
  customWeeks: string;
  classroom: string;
  teacher: string;
}

const initialState: FormState = {
  dayOfWeek: 1,
  startPeriod: 1,
  endPeriod: 2,
  startWeek: 1,
  endWeek: 16,
  weekPattern: 'Every',
  customWeeks: '',
  classroom: '',
  teacher: '',
};

const WEEK_PATTERNS = ['Every', 'Odd', 'Even', 'Custom'] as const;

export function ScheduleFormDialog({ initial, courseName, onSave, onClose }: ScheduleFormDialogProps) {
  const ref = useRef<HTMLDialogElement>(null);
  const [form, setForm] = useState<FormState>(() => initial ? {
    ...initial, classroom: initial.classroom ?? '', customWeeks: initial.customWeeks ?? '', teacher: initial.teacher ?? '',
  } : initialState);
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  useEffect(() => {
    ref.current?.showModal();
  }, []);

  const set = <K extends keyof FormState>(key: K, value: FormState[K]) =>
    setForm((prev) => ({ ...prev, [key]: value }));

  // 客户端校验，减少无效往返；后端仍会再校验一遍（冲突等）。
  const validate = (): string | null => {
    if (form.startPeriod > form.endPeriod) return '结束节次不能早于起始节次';
    if (form.startWeek > form.endWeek) return '结束周不能早于起始周';
    if (form.startWeek < 1 || form.endWeek > 30) return '周次必须在 1-30 之间';
    if (form.weekPattern === 'Custom') {
      const weeks = form.customWeeks.trim().split(/[,，\s]+/);
      if (weeks.some((w) => !/^\d+$/.test(w) || Number(w) < form.startWeek || Number(w) > form.endWeek))
        return `请填写第 ${form.startWeek}–${form.endWeek} 周内的整数周次，用逗号分隔`;
    }
    if (form.startWeek === form.endWeek &&
      ((form.weekPattern === 'Odd' && form.startWeek % 2 === 0) ||
       (form.weekPattern === 'Even' && form.startWeek % 2 === 1))) return '所选周次模式在该范围内没有生效周';
    return null;
  };

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (submitting) return;
    const validationError = validate();
    if (validationError) {
      setError(validationError);
      return;
    }
    setError(null);
    setSubmitting(true);
    try {
      const schedule: WeekScheduleInput = {
        dayOfWeek: form.dayOfWeek,
        startPeriod: form.startPeriod,
        endPeriod: form.endPeriod,
        startWeek: form.startWeek,
        endWeek: form.endWeek,
        weekPattern: form.weekPattern,
        customWeeks: form.weekPattern === 'Custom' ? parseCustomWeeks(form.customWeeks).join(',') : null,
        classroom: form.classroom.trim() || null,
        teacher: form.teacher.trim() || null,
      };
      await onSave(schedule);
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : '保存失败，请稍后重试');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <dialog ref={ref} className={styles.dialog} onCancel={(event) => submitting ? event.preventDefault() : onClose()}>
      <form onSubmit={handleSubmit} className={styles.dialogBody}>
        <h2 className="section-title">{initial ? '编辑排课' : '添加排课'}</h2>
        {courseName ? <p className="muted">课程：{courseName}</p> : null}

        <div className="row" style={{ gap: 12 }}>
          <FormField label="星期" htmlFor="sched-day" required>
            <Select
              id="sched-day"
              value={form.dayOfWeek}
              onChange={(event) => set('dayOfWeek', Number(event.target.value))}
            >
              {WEEKDAYS.map((day) => (
                <option key={day} value={day}>
                  {weekdayLabel(day)}
                </option>
              ))}
            </Select>
          </FormField>
          <FormField label="起始节" htmlFor="sched-startp" required>
            <Select
              id="sched-startp"
              value={form.startPeriod}
              onChange={(event) => set('startPeriod', Number(event.target.value))}
            >
              {Array.from({ length: MAX_PERIOD }, (_, index) => index + 1).map((period) => (
                <option key={period} value={period}>
                  第 {period} 节
                </option>
              ))}
            </Select>
          </FormField>
          <FormField label="结束节" htmlFor="sched-endp" required>
            <Select
              id="sched-endp"
              value={form.endPeriod}
              onChange={(event) => set('endPeriod', Number(event.target.value))}
            >
              {Array.from({ length: MAX_PERIOD }, (_, index) => index + 1).map((period) => (
                <option key={period} value={period}>
                  第 {period} 节
                </option>
              ))}
            </Select>
          </FormField>
        </div>

        <div className="row" style={{ gap: 12 }}>
          <FormField label="起始周" htmlFor="sched-startw" required>
            <TextInput
              id="sched-startw"
              type="number"
              min={1}
              max={30}
              value={form.startWeek}
              onChange={(event) => set('startWeek', Number(event.target.value))}
            />
          </FormField>
          <FormField label="结束周" htmlFor="sched-endw" required>
            <TextInput
              id="sched-endw"
              type="number"
              min={1}
              max={30}
              value={form.endWeek}
              onChange={(event) => set('endWeek', Number(event.target.value))}
            />
          </FormField>
          <FormField label="周次模式" htmlFor="sched-pattern" required>
            <Select
              id="sched-pattern"
              value={form.weekPattern}
              onChange={(event) => set('weekPattern', event.target.value as WeekPattern)}
            >
              {WEEK_PATTERNS.map((pattern) => (
                <option key={pattern} value={pattern}>
                  {WEEK_PATTERN_LABELS[pattern]}
                </option>
              ))}
            </Select>
          </FormField>
        </div>

        {form.weekPattern === 'Custom' ? (
          <FormField label="自定义周次" htmlFor="sched-custom" required hint="逗号分隔，如 1,3,5；须落在起止周区间内">
            <TextInput
              id="sched-custom"
              value={form.customWeeks}
              onChange={(event) => set('customWeeks', event.target.value)}
              placeholder="1,3,5"
            />
          </FormField>
        ) : null}

        <FormField label="本段任课教师" htmlFor="sched-teacher" hint="留空沿用课程教师。不同周由不同老师授课时，请分段添加排课。">
          <TextInput id="sched-teacher" value={form.teacher}
            onChange={(event) => set('teacher', event.target.value)} placeholder="选填，多位教师用顿号分隔" />
        </FormField>

        <FormField label="教室" htmlFor="sched-room">
          <TextInput
            id="sched-room"
            value={form.classroom}
            onChange={(event) => set('classroom', event.target.value)}
            placeholder="选填，如 A101"
          />
        </FormField>

        <p className="small muted">按所有生效教学周检查冲突，单周和双周可共用同一时段。</p>
        {error && <p className="form-error" role="alert">{error}</p>}

        <div className={styles.dialogActions}>
          <Button variant="secondary" size="sm" type="button" onClick={onClose} disabled={submitting}>
            取消
          </Button>
          <Button variant="primary" size="sm" type="submit" loading={submitting}>
            保存排课
          </Button>
        </div>
      </form>
    </dialog>
  );
}
