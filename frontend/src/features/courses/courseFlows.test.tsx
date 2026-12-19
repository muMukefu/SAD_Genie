// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { coursesApi } from '../../api/courses';
import { homeApi } from '../../api/home';
import { CourseCreatePage } from './CourseCreatePage';
import { CourseListPage } from './CourseListPage';
import { TimetablePage } from './TimetablePage';
import { TodoForm } from '../todos/TodoForm';
import { HomePage } from '../home/HomePage';
import { SessionProvider } from '../../app/session/SessionContext';
import type { TodoResponse } from '../../api/types';

function mount(page: React.ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={client}><SessionProvider><MemoryRouter>{page}</MemoryRouter></SessionProvider></QueryClientProvider>);
}

beforeEach(() => {
  HTMLDialogElement.prototype.showModal = function () { this.open = true; };
  HTMLDialogElement.prototype.close = function () { this.open = false; };
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); });

const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }));

it('建课必须有排课，拒绝重复时段，提交含所有排课的单个请求', async () => {
  const create = vi.spyOn(coursesApi, 'create').mockRejectedValue(new Error('测试结束'));
  vi.spyOn(coursesApi, 'termVersion').mockResolvedValue(0);
  vi.spyOn(coursesApi, 'termCalendar').mockRejectedValue(new (await import('../../api/client')).ApiError('http', '未设置校历', 404));
  mount(<CourseCreatePage />);
  fireEvent.change(screen.getByLabelText(/课程号/), { target: { value: '001' } });
  fireEvent.change(screen.getByLabelText(/课程名称/), { target: { value: '设计' } });
  fireEvent.change(await screen.findByLabelText('第一教学周周一'), { target: { value: '2026-09-14' } });
  expect(screen.getByText('创建课程').hasAttribute('disabled')).toBe(true);
  click('＋ 添加排课');
  fireEvent.change(screen.getByLabelText('本段任课教师'), { target: { value: ' 郭玉臣 ' } });
  click('保存排课');
  await screen.findByText('移除');
  click('＋ 添加排课');
  click('保存排课');
  await screen.findByText(/与第 1 条排课冲突/);
  fireEvent.change(screen.getByLabelText(/星期/), { target: { value: '3' } });
  click('保存排课');
  await waitFor(() => expect(screen.getAllByText('移除')).toHaveLength(2));
  click('创建课程');
  await screen.findByText('测试结束');
  expect(create).toHaveBeenCalledTimes(1);
  expect(create.mock.calls[0][0].schedules.map((s) => s.dayOfWeek)).toEqual([1, 3]);
  expect(create.mock.calls[0][0].schedules.map((s) => s.teacher)).toEqual(['郭玉臣', null]);
  expect(create.mock.calls[0][0].firstWeekMonday).toBe('2026-09-14');
});

it('周课表默认打开北京时间当前周，换周显示对应老师并跳过停课周', async () => {
  vi.spyOn(Date, 'now').mockReturnValue(Date.parse('2026-11-09T00:10:00+08:00'));
  vi.spyOn(coursesApi, 'list').mockResolvedValue([{
    id: 'c1', name: '嵌入式系统', code: '101099', teacher: '郭玉臣, 吴坚',
    academicYear: '2026-2027', semester: '1', boardId: 'b1', status: 'Confirmed',
  }]);
  vi.spyOn(coursesApi, 'termCalendar').mockResolvedValue({
    academicYear: '2026-2027', semester: '1', firstWeekMonday: '2026-09-14',
  });
  const slot = { dayOfWeek: 5, startPeriod: 3, endPeriod: 4, classroom: '智信馆319' };
  vi.spyOn(coursesApi, 'schedule').mockResolvedValue([
    { ...slot, id: 's1', startWeek: 1, endWeek: 8, weekPattern: 'Custom', customWeeks: '1,4,5,6,7,8', teacher: '郭玉臣' },
    { ...slot, id: 's2', startWeek: 9, endWeek: 15, weekPattern: 'Every', customWeeks: null, teacher: '吴坚' },
  ]);
  mount(<TimetablePage />);
  const lesson = () => screen.getByRole('link', { name: /嵌入式系统/ });
  await screen.findByText('吴坚');
  expect(lesson().textContent).not.toContain('郭玉臣');
  click('上一周');
  expect(lesson().textContent).toContain('郭玉臣');
  expect(lesson().textContent).not.toContain('吴坚');
  fireEvent.change(screen.getByLabelText('选周'), { target: { value: '2' } });
  expect(screen.queryByRole('link', { name: /嵌入式系统/ })).toBeNull();
});

it('筛选后清空选择，批量退课仅提交当前选中的课程', async () => {
  const course = { code: null, teacher: null, academicYear: '2026-2027', semester: '1', boardId: '', status: 'Pending' as const };
  vi.spyOn(coursesApi, 'list').mockResolvedValue([
    { ...course, id: '1', name: '数学' }, { ...course, id: '2', name: '英语' },
  ]);
  const submit = vi.spyOn(coursesApi, 'batchUnenroll').mockResolvedValue({ requestedCount: 1, distinctCount: 1, deletedCount: 1 });
  mount(<CourseListPage />);
  fireEvent.click(await screen.findByText('批量管理'));
  fireEvent.click(screen.getByLabelText(/全选当前/));
  fireEvent.change(screen.getByLabelText('搜索课程'), { target: { value: '英语' } });
  expect(screen.getByText('批量退课').hasAttribute('disabled')).toBe(true);
  fireEvent.click(screen.getByLabelText(/全选当前/));
  click('批量退课');
  expect(submit).not.toHaveBeenCalled();
  click('确认退课');
  await screen.findByText(/已退选 1 门课程/);
  expect(submit.mock.calls[0][0].map(c => c.id)).toEqual(['2']);
});

it('首页只有一个 Genie 入口，按范围和类型加载，缺校历时引导导入', async () => {
  const agenda = vi.spyOn(homeApi, 'agenda').mockResolvedValue({
    dayCount: 1, days: [], from: '2026-12-15', to: '2026-12-15', missingCalendars: ['2026-2027 · 1'],
  });
  mount(<HomePage />);
  await screen.findByText(/第一学期/);
  expect(screen.getAllByRole('link', { name: /Genie/ })).toHaveLength(1);
  expect(screen.getByRole('link', { name: /周课表/ }).getAttribute('href')).toBe('/courses/timetable');
  expect(screen.getByText(/新建待办/).getAttribute('href')).toBe('/todos/new');
  expect(screen.queryByText('今天没有排课')).toBeNull();
  const splitter = screen.getByRole('separator', { name: '调整课程与待办宽度' });
  expect(splitter.getAttribute('aria-valuenow')).toBe('50');
  click('放大课程');
  expect(splitter.getAttribute('aria-valuenow')).toBe('60');
  click('恢复均分');
  expect(splitter.getAttribute('aria-valuenow')).toBe('50');
  fireEvent.keyDown(splitter, { key: 'ArrowLeft' });
  expect(splitter.getAttribute('aria-valuenow')).toBe('48');
  expect(localStorage.getItem('genie-home-ratio-v2')).toBe('48');
  click('未来 3 天');
  await screen.findByLabelText('待办类型');
  click('未来 7 天');
  fireEvent.change(await screen.findByLabelText('待办类型'), { target: { value: 'Exam' } });
  await waitFor(() => expect(agenda.mock.calls.map(([days, type]) => [days, type]))
    .toEqual([[1, ''], [3, ''], [7, ''], [7, 'Exam']]));
});

it('首页真实日程保留课程详情和待办状态入口', async () => {
  const todo: TodoResponse = {
    id: 'todo-1', type: 'Assignment', scope: 'Personal', title: '课程报告',
    description: null, startTime: null, endTime: null, dueTime: '2026-12-18T15:59:00Z',
    location: null, priority: 'High', status: 'Completed', sourceType: 'Manual',
    sourceUrl: null, lastVerifiedAt: null, courseOfferingId: 'course-1',
    courseName: '软件工程', isSubscribed: false, updatedAt: '2026-12-18T00:00:00Z',
  };
  vi.spyOn(homeApi, 'agenda').mockResolvedValue({
    dayCount: 1, from: '2026-12-18', to: '2026-12-18', missingCalendars: [],
    days: [{ date: '2026-12-18', dayOfWeek: 5, courses: [{
      courseId: 'course-1', scheduleId: 'schedule-1', courseName: '软件工程',
      teacher: '教师', classroom: 'A101', startPeriod: 1, endPeriod: 2,
      week: 14, startTime: '2026-12-18T00:00:00Z', endTime: '2026-12-18T01:35:00Z',
    }], todos: [todo] }],
  });
  mount(<HomePage />);
  expect((await screen.findByRole('link', { name: /软件工程.*A101.*教师/ })).getAttribute('href')).toBe('/courses/course-1');
  const todoLink = screen.getByRole('link', { name: /课程报告/ });
  expect(todoLink.getAttribute('href')).toBe('/todos/todo-1');
  expect(todoLink.textContent).toContain('已完成');
  expect(todoLink.textContent).toContain('高优先级');
  expect(todoLink.textContent).toContain('作业');
});

it('个人待办只显示本人已确认的课程，关闭关联后提交空键', async () => {
  const base = { teacher: null, academicYear: '2026-2027', semester: '1', boardId: '' };
  vi.spyOn(coursesApi, 'list').mockResolvedValue([
    { ...base, id: '1', enrollmentId: 'own', status: 'Confirmed', name: '数学', code: '001' },
    { ...base, id: '2', enrollmentId: 'pending', status: 'Pending', name: '英语', code: '002' },
  ]);
  const submit = vi.fn();
  mount(<TodoForm submitLabel="保存" submitting={false} error={null} onSubmit={submit} onCancel={() => {}} />);
  fireEvent.change(screen.getByLabelText(/标题/), {target: {value:'复习'}});
  fireEvent.change(document.querySelector('input[type="datetime-local"]')!, {target: {value:'2030-01-01T10:00'}});
  const toggle = screen.getByRole('checkbox', {name:'关联课程'});
  fireEvent.click(toggle);
  await screen.findByText('001 · 数学');
  expect(screen.queryByText('002 · 英语')).toBeNull();
  fireEvent.change(screen.getByLabelText(/选择课程/), {target: {value:'own'}});
  click('保存');
  expect(submit).toHaveBeenLastCalledWith(expect.objectContaining({scope:'Personal', linkedEnrollmentId:'own'}));
  fireEvent.click(toggle);
  click('保存');
  expect(submit).toHaveBeenLastCalledWith(expect.objectContaining({linkedEnrollmentId:null}));
});
