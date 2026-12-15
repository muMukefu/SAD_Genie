import { normalizeSemester } from '../../shared/lib/weeks';
import { useState, type FormEvent } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { coursesApi } from '../../api/courses';
import { Button } from '../../shared/components/Button';
import { FormField, Select, TextInput } from '../../shared/components/FormField';
import { PageHeader } from '../../shared/components/PageHeader';
import { errorMessage, fieldError } from '../../shared/lib/errors';
import styles from './courses.module.css';

const SEMESTERS = ['第一学期', '第二学期', '暑期学期'];

export function CourseCreatePage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [name, setName] = useState('');
  const [code, setCode] = useState('');
  const [teacher, setTeacher] = useState('');
  const [academicYear, setAcademicYear] = useState('2026-2027');
  const [semester, setSemester] = useState(normalizeSemester(SEMESTERS[0]));
  const [error, setError] = useState<unknown>(null);

  const mutation = useMutation({
    mutationFn: () =>
      coursesApi.create({
        name: name.trim(),
        code: code.trim() || null,
        teacher: teacher.trim() || null,
        academicYear: academicYear.trim(),
        semester: normalizeSemester(semester),
      }),
    onSuccess: async (course) => {
      await queryClient.invalidateQueries({ queryKey: ['courses'] });
      navigate(`/courses/${course.id}`, { replace: true, state: { justCreated: true } });
    },
    onError: (err) => setError(err),
  });

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (mutation.isPending) return;
    setError(null);
    mutation.mutate();
  }

  return (
    <div className="page">
      <PageHeader
        title="手动新建课程"
        subtitle="创建后为待确认状态，核对信息并确认后才会生成板块、触发提醒。"
        backTo="/courses"
        backLabel="返回课程列表"
      />

      <form className={`card stack-lg ${styles.formCard}`} onSubmit={handleSubmit} noValidate>
        {error ? (
          <p className="form-error" role="alert">
            {errorMessage(error)}
          </p>
        ) : null}

        <FormField label="课程名称" htmlFor="course-name" required error={fieldError(error, 'name')}>
          <TextInput
            id="course-name"
            required
            maxLength={100}
            value={name}
            invalid={Boolean(fieldError(error, 'name'))}
            onChange={(event) => setName(event.target.value)}
            placeholder="例如：数据库系统"
          />
        </FormField>

        <div className={styles.filters}>
          <FormField label="学年" htmlFor="course-year" required error={fieldError(error, 'academicYear')}>
            <TextInput
              id="course-year"
              required
              maxLength={20}
              value={academicYear}
              invalid={Boolean(fieldError(error, 'academicYear'))}
              onChange={(event) => setAcademicYear(event.target.value)}
              placeholder="2026-2027"
            />
          </FormField>
          <FormField label="学期" htmlFor="course-semester" required error={fieldError(error, 'semester')}>
            <Select
              id="course-semester"
              required
              value={semester}
              invalid={Boolean(fieldError(error, 'semester'))}
              onChange={(event) => setSemester(event.target.value)}
            >
              {SEMESTERS.map((item) => (
                <option key={item} value={normalizeSemester(item)}>
                  {item}
                </option>
              ))}
            </Select>
          </FormField>
        </div>

        <div className={styles.filters}>
          <FormField label="课程代码" htmlFor="course-code" hint="选填，最多 50 字符" error={fieldError(error, 'code')}>
            <TextInput
              id="course-code"
              maxLength={50}
              value={code}
              onChange={(event) => setCode(event.target.value)}
              placeholder="例如：CS310"
            />
          </FormField>
          <FormField label="授课教师" htmlFor="course-teacher" hint="选填，最多 50 字符" error={fieldError(error, 'teacher')}>
            <TextInput
              id="course-teacher"
              maxLength={50}
              value={teacher}
              onChange={(event) => setTeacher(event.target.value)}
              placeholder="例如：张老师"
            />
          </FormField>
        </div>

        <p className="small muted">创建成功后进入课程详情，可核对信息并点击「确认课程」。</p>

        <div className="row">
          <Button type="submit" loading={mutation.isPending} disabled={!name.trim() || !academicYear.trim()}>
            {mutation.isPending ? '创建中…' : '创建课程'}
          </Button>
          <Button variant="secondary" onClick={() => navigate('/courses')} disabled={mutation.isPending}>
            取消
          </Button>
        </div>
      </form>
    </div>
  );
}
