import { normalizeSemester, semesterLabel } from '../../shared/lib/weeks';
import { useEffect, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { Link, useNavigate } from 'react-router-dom';
import { coursesApi } from '../../api/courses';
import { ApiError } from '../../api/client';
import type {
  IcsCourseDraft,
  IcsImportConfirmResponse,
  IcsImportPreviewResponse,
  IcsScheduleDraft,
  UrpTermOption,
  WeekPattern,
} from '../../api/types';
import { Badge } from '../../shared/components/Badges';
import { Button, buttonClass } from '../../shared/components/Button';
import { FormField, Select, TextArea, TextInput } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { EmptyState, InlineError, LoadingState } from '../../shared/components/States';
import { errorMessage } from '../../shared/lib/errors';
import { COURSE_STATUS_LABELS } from '../../shared/lib/labels';
import { MAX_PERIOD, weekdayLabel } from '../../shared/lib/periods';
import { WEEK_PATTERN_LABELS, hasUsableBoard, parseCustomWeeks } from '../../shared/lib/weeks';
import { invalidateCourseData } from './invalidateCourses';
import styles from './import.module.css';

type Mode = 'urp' | 'ics';

interface DraftSchedule extends IcsScheduleDraft {
  key: string;
}

interface DraftCourse {
  key: string;
  selected: boolean;
  name: string;
  code: string;
  teacher: string;
  academicYear: string;
  semester: string;
  schedules: DraftSchedule[];
  conflicts: string[];
}

type TermOverrides = Partial<Pick<IcsCourseDraft, 'academicYear' | 'semester'>>;

function toDrafts(preview: IcsImportPreviewResponse, overrides: TermOverrides): DraftCourse[] {
  return preview.courses.map((course, courseIndex) => ({
    key: `course-${courseIndex}`,
    selected: true,
    name: course.name,
    code: course.code ?? '',
    teacher: course.teacher ?? '',
    academicYear: overrides.academicYear ?? course.academicYear,
    semester: overrides.semester ?? course.semester,
    schedules: course.schedules.map((schedule, scheduleIndex) => ({
      ...schedule,
      key: `course-${courseIndex}-schedule-${scheduleIndex}`,
    })),
    conflicts: course.conflicts,
  }));
}

function validateDrafts(drafts: DraftCourse[]): string | null {
  for (const course of drafts) {
    if (!course.name.trim()) return `「${course.name || '未命名课程'}」缺少课程名称`;
    if (!course.academicYear.trim() || !course.semester.trim()) return `「${course.name}」缺少学年或学期`;
    if (course.schedules.length === 0) return `「${course.name}」没有排课`;
    for (const schedule of course.schedules) {
      if (schedule.dayOfWeek < 1 || schedule.dayOfWeek > 7) return `「${course.name}」排课星期不合法`;
      if (
        !Number.isInteger(schedule.startPeriod) ||
        !Number.isInteger(schedule.endPeriod) ||
        schedule.startPeriod < 1 ||
        schedule.endPeriod > MAX_PERIOD ||
        schedule.startPeriod > schedule.endPeriod
      ) {
        return `「${course.name}」的节次区间不合法`;
      }
      if (
        !Number.isInteger(schedule.startWeek) ||
        !Number.isInteger(schedule.endWeek) ||
        schedule.startWeek < 1 ||
        schedule.endWeek > 30 ||
        schedule.startWeek > schedule.endWeek
      ) {
        return `「${course.name}」的周次区间不合法`;
      }
      if (schedule.weekPattern === 'Custom') {
        const weeks = (schedule.customWeeks ?? '')
          .split(/[,，\s]+/)
          .filter(Boolean)
          .map(Number);
        if (
          weeks.length === 0 ||
          weeks.some((week) => !Number.isInteger(week) || week < schedule.startWeek || week > schedule.endWeek)
        ) {
          return `「${course.name}」的自定义周次必须是第 ${schedule.startWeek}–${schedule.endWeek} 周内的整数`;
        }
      }
    }
  }
  return null;
}

function toPayload(course: DraftCourse): IcsCourseDraft {
  return {
    name: course.name.trim(),
    code: course.code.trim() || null,
    teacher: course.teacher.trim() || null,
    academicYear: course.academicYear.trim(),
    semester: normalizeSemester(course.semester),
    schedules: course.schedules.map(({ key: _key, ...schedule }) => ({
      ...schedule,
      customWeeks: schedule.weekPattern === 'Custom' ? parseCustomWeeks(schedule.customWeeks).join(',') : null,
      classroom: schedule.classroom?.trim() || null,
    })),
    conflicts: course.conflicts,
  };
}

function scheduleSummary(schedule: DraftSchedule): string {
  return `${weekdayLabel(schedule.dayOfWeek)} 第 ${schedule.startPeriod}–${schedule.endPeriod} 节`;
}

export function ImportPage() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const [mode, setMode] = useState<Mode>('urp');

  const [studentId, setStudentId] = useState('');
  const [password, setPassword] = useState('');
  const [terms, setTerms] = useState<UrpTermOption[]>([]);
  const [selectedTermName, setSelectedTermName] = useState('');
  const [termsLoading, setTermsLoading] = useState(false);
  const [termsError, setTermsError] = useState<unknown>(null);

  const [file, setFile] = useState<File | null>(null);
  const [text, setText] = useState('');
  const [academicYearInput, setAcademicYearInput] = useState('');
  const [semesterInput, setSemesterInput] = useState('');
  const [firstMonday, setFirstMonday] = useState('');

  const [preview, setPreview] = useState<IcsImportPreviewResponse | null>(null);
  const [previewYear, setPreviewYear] = useState('');
  const [previewSemester, setPreviewSemester] = useState('');
  const [drafts, setDrafts] = useState<DraftCourse[]>([]);
  const [previewLoading, setPreviewLoading] = useState(false);
  const [previewError, setPreviewError] = useState<unknown>(null);
  const [localError, setLocalError] = useState<Error | null>(null);

  const [confirming, setConfirming] = useState(false);
  const [confirmError, setConfirmError] = useState<unknown>(null);
  const [confirmResult, setConfirmResult] = useState<IcsImportConfirmResponse | null>(null);

  const abortRef = useRef<AbortController | null>(null);
  const fileInputRef = useRef<HTMLInputElement>(null);

  useEffect(() => () => abortRef.current?.abort(), []);

  function cancelPending() {
    abortRef.current?.abort();
    abortRef.current = null;
    setPreviewLoading(false);
    setTermsLoading(false);
  }

  function finishRequest(controller: AbortController) {
    if (abortRef.current !== controller) return;
    abortRef.current = null;
    setPreviewLoading(false);
    setTermsLoading(false);
  }

  function resetPreviewState() {
    setPreview(null);
    setDrafts([]);
    setPreviewYear('');
    setPreviewSemester('');
    setPreviewError(null);
    setLocalError(null);
    setConfirmResult(null);
    setConfirmError(null);
  }

  function changePreviewInput<T>(setValue: (value: T) => void, value: T) {
    cancelPending();
    resetPreviewState();
    setValue(value);
  }

  function switchMode(next: Mode) {
    if (next === mode || confirming) return;
    cancelPending();
    setMode(next);
    setStudentId('');
    setPassword('');
    setTerms([]);
    setSelectedTermName('');
    setTermsError(null);
    resetPreviewState();
  }

  function applyPreview(result: IcsImportPreviewResponse, overrides: TermOverrides = {}) {
    setPreview(result);
    setPreviewYear(overrides.academicYear ?? result.academicYear);
    setPreviewSemester(semesterLabel(overrides.semester ?? result.semester));
    setDrafts(toDrafts(result, overrides));
    setLocalError(null);
    setConfirmResult(null);
    setConfirmError(null);
  }

  async function loadTerms() {
    if (confirming) return;
    if (!studentId.trim() || !password) {
      setTermsError(new Error('请先填写学号和密码'));
      return;
    }
    cancelPending();
    resetPreviewState();
    const controller = new AbortController();
    abortRef.current = controller;
    setTermsLoading(true);
    setTermsError(null);
    try {
      const result = await coursesApi.fetchTerms(studentId.trim(), password, controller.signal);
      if (controller.signal.aborted) return;
      setTerms(result);
      setSelectedTermName((selected) =>
        result.some((term) => term.name === selected) ? selected : result.find((term) => term.isCurrent)?.name ?? '',
      );
    } catch (error) {
      if (!controller.signal.aborted) setTermsError(error);
    } finally {
      finishRequest(controller);
    }
  }

  async function previewUrp() {
    if (confirming) return;
    cancelPending();
    resetPreviewState();
    if (!studentId.trim() || !password) {
      setPreviewError(new Error('请填写学号和 IAM 密码'));
      return;
    }
    const controller = new AbortController();
    abortRef.current = controller;
    setPreviewLoading(true);
    try {
      const result = await coursesApi.fetchUrpPreview(
        studentId.trim(),
        password,
        selectedTermName || undefined,
        controller.signal,
      );
      if (controller.signal.aborted) return;
      applyPreview(result);
      setPassword('');
    } catch (error) {
      if (!controller.signal.aborted) setPreviewError(error);
    } finally {
      finishRequest(controller);
    }
  }

  async function previewIcs() {
    if (confirming) return;
    cancelPending();
    resetPreviewState();
    if (!file && !text.trim()) {
      setLocalError(new Error('请上传 .ics 文件或粘贴 ICS 文本'));
      return;
    }
    if (firstMonday) {
      const parsed = new Date(`${firstMonday}T00:00:00Z`);
      if (Number.isNaN(parsed.getTime()) || parsed.getUTCDay() !== 1) {
        setLocalError(new Error('第一教学周周一必须是周一（YYYY-MM-DD）'));
        return;
      }
    }
    const controller = new AbortController();
    abortRef.current = controller;
    setPreviewLoading(true);
    const formData = new FormData();
    if (file) formData.append('file', file, file.name);
    else formData.append('text', text);
    const overrides = {
      academicYear: academicYearInput.trim() || undefined,
      semester: semesterInput.trim() || undefined,
    };
    try {
      const result = await coursesApi.previewIcs(
        formData,
        { ...overrides, firstMonday: firstMonday || undefined },
        controller.signal,
      );
      if (controller.signal.aborted) return;
      applyPreview(result, overrides);
    } catch (error) {
      if (!controller.signal.aborted) setPreviewError(error);
    } finally {
      finishRequest(controller);
    }
  }

  function patchDraft(key: string, patch: Partial<DraftCourse>) {
    setDrafts((prev) => prev.map((draft) => (draft.key === key ? { ...draft, ...patch } : draft)));
  }

  function patchSchedule(courseKey: string, scheduleKey: string, patch: Partial<DraftSchedule>) {
    setDrafts((prev) =>
      prev.map((course) =>
        course.key === courseKey
          ? {
              ...course,
              schedules: course.schedules.map((schedule) =>
                schedule.key === scheduleKey ? { ...schedule, ...patch } : schedule,
              ),
            }
          : course,
      ),
    );
  }

  function changePreviewTerm(field: 'academicYear' | 'semester', value: string) {
    if (field === 'academicYear') setPreviewYear(value);
    else setPreviewSemester(value);
    setDrafts((prev) => prev.map((draft) => ({ ...draft, [field]: value })));
  }

  const selectedDrafts = drafts.filter((draft) => draft.selected);
  const allSelected = drafts.length > 0 && selectedDrafts.length === drafts.length;

  function toggleAll(checked: boolean) {
    setDrafts((prev) => prev.map((draft) => ({ ...draft, selected: checked })));
  }

  async function handleConfirm() {
    if (!preview || confirming || confirmResult || abortRef.current) return;
    if (selectedDrafts.length === 0) {
      setLocalError(new Error('请至少勾选一门课程'));
      return;
    }
    const validation = validateDrafts(selectedDrafts);
    if (validation) {
      setLocalError(new Error(validation));
      return;
    }
    setLocalError(null);
    setConfirmError(null);
    setConfirming(true);
    try {
      const result = await coursesApi.confirmImport(preview.source, selectedDrafts.map(toPayload), preview.firstWeekMonday);
      setConfirmResult(result);
      await invalidateCourseData(queryClient);
    } catch (error) {
      setConfirmError(error);
    } finally {
      setConfirming(false);
    }
  }

  const sourceLabel = preview
    ? preview.source === 'urp'
      ? '同济教务'
      : preview.source === 'text'
        ? '粘贴文本'
        : preview.source
    : '';

  return (
    <div className="page">
      <PageHeader
        title="导入课表"
        subtitle="从同济教务一键抓取，或上传/粘贴 ICS。预览确认后才入库。"
        backTo="/courses"
        backLabel="返回课程列表"
        actions={
          <Link className={buttonClass('secondary', 'sm')} to="/courses/import/history">
            导入历史
          </Link>
        }
      />

      <div className={styles.tabs} role="tablist" aria-label="导入来源">
        <button
          type="button"
          role="tab"
          aria-selected={mode === 'urp'}
          disabled={confirming}
          className={buttonClass(mode === 'urp' ? 'primary' : 'secondary', 'sm')}
          onClick={() => switchMode('urp')}
        >
          教务导入
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={mode === 'ics'}
          disabled={confirming}
          className={buttonClass(mode === 'ics' ? 'primary' : 'secondary', 'sm')}
          onClick={() => switchMode('ics')}
        >
          ICS 导入
        </button>
      </div>

      <fieldset className={styles.importFields} disabled={confirming}>
        {mode === 'urp' ? (
          <section className={`card ${styles.panel}`}>
            <h2 className="section-title">同济教务一键抓取</h2>
            <div className={styles.credentialsHint}>
              学号和密码只在当前页面临时使用，不会写入缓存、持久化或日志；抓取成功后立即清空密码。
            </div>
            <div className={styles.twoCol}>
              <FormField label="学号" htmlFor="import-student-id" required>
                <TextInput
                  id="import-student-id"
                  value={studentId}
                  onChange={(event) => {
                    changePreviewInput(setStudentId, event.target.value);
                    setTerms([]);
                    setSelectedTermName('');
                    setTermsError(null);
                  }}
                  autoComplete="off"
                  placeholder="例如：1951234"
                />
              </FormField>
              <FormField label="IAM 密码" htmlFor="import-password" required>
                <TextInput
                  id="import-password"
                  type="password"
                  value={password}
                  onChange={(event) => {
                    changePreviewInput(setPassword, event.target.value);
                    setTermsError(null);
                  }}
                  autoComplete="off"
                  placeholder="仅本次抓取使用"
                />
              </FormField>
            </div>
            <div className="row">
              <Button
                variant="secondary"
                size="sm"
                onClick={() => void loadTerms()}
                loading={termsLoading}
                disabled={!studentId.trim() || !password}
              >
                获取学期列表
              </Button>
              {terms.length > 0 ? (
                <Select
                  aria-label="选择学期"
                  value={selectedTermName}
                  onChange={(event) => changePreviewInput(setSelectedTermName, event.target.value)}
                  style={{ width: 260 }}
                >
                  <option value="">当前学期（默认）</option>
                  {terms.map((term) => (
                    <option key={term.calendarId} value={term.name}>
                      {term.name}
                      {term.isCurrent ? '（当前）' : ''}
                    </option>
                  ))}
                </Select>
              ) : (
                <span className="small muted">不选学期则抓取当前学期</span>
              )}
            </div>
            <InlineError error={termsError} />
            <div className="row">
              <Button onClick={() => void previewUrp()} loading={previewLoading} disabled={!studentId.trim() || !password}>
                抓取课表并预览
              </Button>
              <Button variant="ghost" size="sm" onClick={() => switchMode('ics')}>
                登录失败？改用 ICS
              </Button>
            </div>
          </section>
        ) : (
          <section className={`card ${styles.panel}`}>
            <h2 className="section-title">ICS 文件 / 文本导入</h2>
            <div className={styles.note}>
              支持上传 .ics 文件或直接粘贴文本；若日历缺少教学周标记，请补充「第一教学周周一」。
            </div>
            <FormField label="选择 .ics 文件" htmlFor="import-ics-file" hint="与下方文本二选一，文件优先">
              <input
                id="import-ics-file"
                ref={fileInputRef}
                type="file"
                accept=".ics,text/calendar"
                onChange={(event) => changePreviewInput(setFile, event.target.files?.[0] ?? null)}
              />
            </FormField>
            {file ? (
              <div className="row small">
                <span>已选择：{file.name}</span>
                <Button
                  variant="ghost"
                  size="sm"
                  onClick={() => {
                    if (fileInputRef.current) fileInputRef.current.value = '';
                    changePreviewInput(setFile, null);
                  }}
                >
                  移除文件
                </Button>
              </div>
            ) : null}
            <FormField label="或粘贴 ICS 文本" htmlFor="import-ics-text">
              <TextArea
                id="import-ics-text"
                value={text}
                onChange={(event) => changePreviewInput(setText, event.target.value)}
                placeholder="BEGIN:VCALENDAR …"
              />
            </FormField>
            <div className={styles.twoCol}>
              <FormField label="学年（可选）" htmlFor="import-year" hint="覆盖 ICS 中的学年">
                <TextInput
                  id="import-year"
                  value={academicYearInput}
                  onChange={(event) => changePreviewInput(setAcademicYearInput, event.target.value)}
                  placeholder="2026-2027"
                />
              </FormField>
              <FormField label="学期（可选）" htmlFor="import-semester" hint="覆盖 ICS 中的学期">
                <TextInput
                  id="import-semester"
                  value={semesterInput}
                  onChange={(event) => changePreviewInput(setSemesterInput, event.target.value)}
                  placeholder="第一学期"
                />
              </FormField>
            </div>
            <FormField label="第一教学周周一（可选）" htmlFor="import-first-monday" hint="格式 YYYY-MM-DD，必须是周一">
              <TextInput
                id="import-first-monday"
                type="date"
                value={firstMonday}
                onChange={(event) => changePreviewInput(setFirstMonday, event.target.value)}
              />
            </FormField>
            <div className="row">
              <Button onClick={() => void previewIcs()} loading={previewLoading}>
                解析并预览
              </Button>
            </div>
          </section>
        )}
      </fieldset>

      {!preview ? <InlineError error={localError} /> : null}
      {previewLoading ? <LoadingState label="正在解析课表…" /> : null}
      {previewError ? (
        <div className="card stack">
          <p className="form-error" role="alert">
            {errorMessage(previewError)}
          </p>
          <div className="row">
            <Button variant="secondary" size="sm" onClick={() => setPreviewError(null)}>
              关闭
            </Button>
            {mode === 'urp' ? (
              <Button size="sm" variant="ghost" onClick={() => switchMode('ics')}>
                改用 ICS 导入
              </Button>
            ) : null}
          </div>
        </div>
      ) : null}

      {preview ? (
        <fieldset className={`stack-lg ${styles.importFields}`} disabled={confirming}>
          <div className={`card ${styles.previewHead}`}>
            <div className="row-between">
              <h2 className="section-title">导入预览</h2>
              <Badge tone="primary">来源：{sourceLabel}</Badge>
            </div>
            <div className={styles.metaRow}>
              <span>课程 {preview.courses.length} 门</span>
              <span>冲突 {preview.conflictsCount} 处</span>
              <span>第一教学周周一：{preview.firstWeekMonday ?? '未提供'}</span>
            </div>
            <div className={styles.twoCol}>
              <FormField label="顶层学年" htmlFor="preview-year" hint="修改后回填到所有课程草稿">
                <TextInput
                  id="preview-year"
                  value={previewYear}
                  onChange={(event) => changePreviewTerm('academicYear', event.target.value)}
                />
              </FormField>
              <FormField label="顶层学期" htmlFor="preview-semester" hint="修改后回填到所有课程草稿">
                <TextInput
                  id="preview-semester"
                  value={previewSemester}
                  onChange={(event) => changePreviewTerm('semester', event.target.value)}
                />
              </FormField>
            </div>
            <label className={styles.checkboxRow}>
              <input
                type="checkbox"
                className={styles.checkbox}
                checked={allSelected}
                onChange={(event) => toggleAll(event.target.checked)}
              />
              全选课程（已选 {selectedDrafts.length} / {drafts.length}）
            </label>
            <p className={styles.note}>
              勾选并核对后点击确认；只有勾选的课程会入库。零课程或零勾选时无法确认。
            </p>
          </div>

          {drafts.map((course) => (
            <article key={course.key} className={styles.draftCard}>
              <div className={styles.draftHead}>
                <label className={styles.checkboxRow}>
                  <input
                    type="checkbox"
                    className={styles.checkbox}
                    checked={course.selected}
                    onChange={(event) => patchDraft(course.key, { selected: event.target.checked })}
                  />
                  {course.name || '未命名课程'}
                </label>
                <span className="small muted">{course.schedules.length} 条排课</span>
              </div>

              <div className={styles.twoCol}>
                <FormField label="课程名称" htmlFor={`${course.key}-name`} required>
                  <TextInput
                    id={`${course.key}-name`}
                    value={course.name}
                    onChange={(event) => patchDraft(course.key, { name: event.target.value })}
                  />
                </FormField>
                <div className={styles.twoCol}>
                  <FormField label="课程代码" htmlFor={`${course.key}-code`}>
                    <TextInput
                      id={`${course.key}-code`}
                      value={course.code}
                      onChange={(event) => patchDraft(course.key, { code: event.target.value })}
                    />
                  </FormField>
                  <FormField label="教师" htmlFor={`${course.key}-teacher`}>
                    <TextInput
                      id={`${course.key}-teacher`}
                      value={course.teacher}
                      onChange={(event) => patchDraft(course.key, { teacher: event.target.value })}
                    />
                  </FormField>
                </div>
              </div>

              <div className={styles.twoCol}>
                <FormField label="学年" htmlFor={`${course.key}-year`} required>
                  <TextInput
                    id={`${course.key}-year`}
                    value={course.academicYear}
                    onChange={(event) => patchDraft(course.key, { academicYear: event.target.value })}
                  />
                </FormField>
                <FormField label="学期" htmlFor={`${course.key}-semester`} required>
                  <TextInput
                    id={`${course.key}-semester`}
                    value={semesterLabel(course.semester)}
                    onChange={(event) => patchDraft(course.key, { semester: event.target.value })}
                  />
                </FormField>
              </div>

              {course.conflicts.length > 0 ? (
                <div className={styles.conflicts}>
                  <strong>原始预览结果：与现有课表冲突 {course.conflicts.length} 处（编辑排课后不自动重算）</strong>
                  {course.conflicts.map((conflict) => (
                    <span key={conflict}>· {conflict}</span>
                  ))}
                </div>
              ) : null}

              <div className={styles.scheduleList}>
                {course.schedules.map((schedule) => (
                  <div key={schedule.key} className={styles.scheduleItem}>
                    <label className={styles.fieldTiny}>
                      星期
                      <Select
                        value={schedule.dayOfWeek}
                        onChange={(event) =>
                          patchSchedule(course.key, schedule.key, { dayOfWeek: Number(event.target.value) })
                        }
                        aria-label={`${scheduleSummary(schedule)} 星期`}
                      >
                        {[1, 2, 3, 4, 5, 6, 7].map((day) => (
                          <option key={day} value={day}>
                            {weekdayLabel(day)}
                          </option>
                        ))}
                      </Select>
                    </label>
                    <label className={styles.fieldTiny}>
                      节次
                      <div className="row" style={{ gap: 4, flexWrap: 'nowrap' }}>
                        <TextInput
                          type="number"
                          min={1}
                          max={MAX_PERIOD}
                          value={schedule.startPeriod}
                          onChange={(event) =>
                            patchSchedule(course.key, schedule.key, { startPeriod: Number(event.target.value) })
                          }
                          aria-label="起始节次"
                          style={{ width: 64 }}
                        />
                        <span>–</span>
                        <TextInput
                          type="number"
                          min={1}
                          max={MAX_PERIOD}
                          value={schedule.endPeriod}
                          onChange={(event) =>
                            patchSchedule(course.key, schedule.key, { endPeriod: Number(event.target.value) })
                          }
                          aria-label="结束节次"
                          style={{ width: 64 }}
                        />
                      </div>
                    </label>
                    <label className={styles.fieldTiny}>
                      周次
                      <div className="row" style={{ gap: 4, flexWrap: 'nowrap' }}>
                        <TextInput
                          type="number"
                          min={1}
                          max={30}
                          value={schedule.startWeek}
                          onChange={(event) =>
                            patchSchedule(course.key, schedule.key, { startWeek: Number(event.target.value) })
                          }
                          aria-label="起始周"
                          style={{ width: 64 }}
                        />
                        <span>–</span>
                        <TextInput
                          type="number"
                          min={1}
                          max={30}
                          value={schedule.endWeek}
                          onChange={(event) =>
                            patchSchedule(course.key, schedule.key, { endWeek: Number(event.target.value) })
                          }
                          aria-label="结束周"
                          style={{ width: 64 }}
                        />
                      </div>
                    </label>
                    <label className={styles.fieldTiny}>
                      周次模式
                      <Select
                        value={schedule.weekPattern}
                        onChange={(event) =>
                          patchSchedule(course.key, schedule.key, {
                            weekPattern: event.target.value as WeekPattern,
                          })
                        }
                        aria-label="周次模式"
                      >
                        {(Object.keys(WEEK_PATTERN_LABELS) as WeekPattern[]).map((pattern) => (
                          <option key={pattern} value={pattern}>
                            {WEEK_PATTERN_LABELS[pattern]}
                          </option>
                        ))}
                      </Select>
                    </label>
                    {schedule.weekPattern === 'Custom' ? (
                      <label className={styles.fieldTiny}>
                        自定义周次
                        <TextInput
                          value={schedule.customWeeks ?? ''}
                          onChange={(event) =>
                            patchSchedule(course.key, schedule.key, { customWeeks: event.target.value })
                          }
                          placeholder="如 3,5,9,11"
                          aria-label="自定义周次"
                        />
                      </label>
                    ) : null}
                    <label className={styles.fieldTiny}>
                      教室
                      <TextInput
                        value={schedule.classroom ?? ''}
                        onChange={(event) =>
                          patchSchedule(course.key, schedule.key, { classroom: event.target.value })
                        }
                        placeholder="教学楼 A101"
                        aria-label="教室"
                      />
                    </label>
                  </div>
                ))}
              </div>
            </article>
          ))}

          {confirmResult ? (
            <section className={styles.resultCard}>
              <h2 className="section-title">已处理 {confirmResult.importedCount} 门课程</h2>
              <div className={styles.resultList}>
                {confirmResult.courses.map((course) => (
                  <div key={course.id} className={styles.resultItem}>
                    <span>
                      {course.name}{' '}
                      <Badge tone={course.status === 'Confirmed' ? 'success' : 'defense'}>
                        {COURSE_STATUS_LABELS[course.status]}
                      </Badge>
                    </span>
                    <div className="row">
                      <Link className={buttonClass('ghost', 'sm')} to={`/courses/${course.id}`}>
                        课程详情
                      </Link>
                      {hasUsableBoard(course) ? (
                        <Link className={buttonClass('ghost', 'sm')} to={`/boards/${course.boardId}`}>
                          课程板块
                        </Link>
                      ) : null}
                    </div>
                  </div>
                ))}
              </div>
              <div className="row">
                <Button variant="secondary" size="sm" onClick={() => navigate('/courses/timetable')}>
                  查看周课表
                </Button>
                <Button variant="ghost" size="sm" onClick={() => navigate('/courses/import/history')}>
                  查看导入历史
                </Button>
              </div>
            </section>
          ) : null}

          {confirmError ? (
            <div className="card stack">
              <p className="form-error" role="alert">
                {errorMessage(confirmError)}
              </p>
              {confirmError instanceof ApiError && confirmError.kind === 'network' ? (
                <p className="small muted">
                  结果不明确：请先到课程列表和导入历史核对是否已入库，再决定是否重试。
                </p>
              ) : null}
            </div>
          ) : null}

          <InlineError error={localError} />
          <div className="row">
            <Button
              onClick={() => void handleConfirm()}
              loading={confirming}
              disabled={selectedDrafts.length === 0 || Boolean(confirmResult)}
            >
              {confirmResult ? '已确认入库' : `确认导入已选 ${selectedDrafts.length} 门`}
            </Button>
            <span className="small muted">确认后按钮会禁用并停止自动重试，避免重复入库。</span>
          </div>
        </fieldset>
      ) : null}

      {!preview && !previewLoading && !previewError ? (
        <EmptyState title="还没有预览结果" description="完成上方步骤后，这里会展示可勾选、可编辑的课程草稿。" />
      ) : null}
    </div>
  );
}
