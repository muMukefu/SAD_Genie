import { Navigate, Route, Routes, useLocation } from 'react-router-dom';
import type { ReactNode } from 'react';
import { useSession } from './session/SessionContext';
import { AuthLayout } from '../layouts/AuthLayout';
import { AppLayout } from '../layouts/AppLayout';
import { LoginPage } from '../features/auth/LoginPage';
import { RegisterPage } from '../features/auth/RegisterPage';
import { HomePage } from '../features/home/HomePage';
import { CourseListPage } from '../features/courses/CourseListPage';
import { CourseCreatePage } from '../features/courses/CourseCreatePage';
import { CourseDetailPage } from '../features/courses/CourseDetailPage';
import { TimetablePage } from '../features/courses/TimetablePage';
import { ImportPage } from '../features/courses/ImportPage';
import { ImportHistoryPage } from '../features/courses/ImportHistoryPage';
import { TodoListPage } from '../features/todos/TodoListPage';
import { TodoCreatePage } from '../features/todos/TodoCreatePage';
import { TodoDetailPage } from '../features/todos/TodoDetailPage';
import { TodoEditPage } from '../features/todos/TodoEditPage';
import { BoardListPage } from '../features/boards/BoardListPage';
import { BoardPage } from '../features/boards/BoardPage';
import { PostCreatePage } from '../features/boards/PostCreatePage';
import { PostDetailPage } from '../features/boards/PostDetailPage';
import { GeniePage } from '../features/genie/GeniePage';
import { ProfilePage } from '../features/profile/ProfilePage';
import { SettingsPage } from '../features/profile/SettingsPage';
import { AiReplySettingsPage } from '../features/profile/AiReplySettingsPage';
import { RemindersPage } from '../features/reminders/RemindersPage';
import { NotFoundPage } from '../features/notfound/NotFoundPage';
import { ReviewQueuePage } from '../features/admin/ReviewQueuePage';
import { AdminLayout, OverviewPage } from '../features/admin/AdminLayout';
import { ContentPage, ReportsPage, MembersPage, LogsPage } from '../features/admin/ManagementPages';

function RequireAuth({ children }: { children: ReactNode }) {
  const { session } = useSession();
  const location = useLocation();
  if (!session) {
    return <Navigate to="/login" replace state={{ from: `${location.pathname}${location.search}` }} />;
  }
  return <>{children}</>;
}

function GuestOnly({ children }: { children: ReactNode }) {
  const { session } = useSession();
  if (session) return <Navigate to="/home" replace />;
  return <>{children}</>;
}

export function AppRoutes() {
  const { session } = useSession();
  if (session?.role === 'Admin') return (
    <Routes>
      <Route path="/admin" element={<AdminLayout />}>
        <Route index element={<OverviewPage />} />
        <Route path="reports" element={<ReportsPage />} />
        <Route path="reviews" element={<ReviewQueuePage />} />
        <Route path="content" element={<ContentPage />} />
        <Route path="users" element={<MembersPage />} />
        <Route path="actions" element={<LogsPage />} />
      </Route>
      <Route path="*" element={<Navigate to="/admin" replace />} />
    </Routes>
  );
  return (
    <Routes>
      <Route
        element={
          <GuestOnly>
            <AuthLayout />
          </GuestOnly>
        }
      >
        <Route path="/login" element={<LoginPage />} />
        <Route path="/register" element={<RegisterPage />} />
      </Route>

      <Route
        element={
          <RequireAuth>
            <AppLayout />
          </RequireAuth>
        }
      >
        <Route path="/home" element={<HomePage />} />
        <Route path="/courses" element={<CourseListPage />} />
        <Route path="/courses/new" element={<CourseCreatePage />} />
        <Route path="/courses/timetable" element={<TimetablePage />} />
        <Route path="/courses/import" element={<ImportPage />} />
        <Route path="/courses/import/history" element={<ImportHistoryPage />} />
        <Route path="/courses/:courseId" element={<CourseDetailPage />} />
        <Route path="/todos" element={<TodoListPage />} />
        <Route path="/todos/new" element={<TodoCreatePage />} />
        <Route path="/todos/:id" element={<TodoDetailPage />} />
        <Route path="/todos/:id/edit" element={<TodoEditPage />} />
        <Route path="/boards" element={<BoardListPage />} />
        <Route path="/boards/new" element={<PostCreatePage />} />
        <Route path="/boards/:boardId" element={<BoardPage />} />
        <Route path="/boards/:boardId/new" element={<PostCreatePage />} />
        <Route path="/posts/:postId" element={<PostDetailPage />} />
        <Route path="/genie" element={<GeniePage />} />
        <Route path="/me" element={<ProfilePage />} />
        <Route path="/me/settings" element={<SettingsPage />} />
        <Route path="/me/ai-reply" element={<AiReplySettingsPage />} />
        <Route path="/me/favorites" element={<Navigate to="/me?tab=favorites" replace />} />
        <Route path="/admin/*" element={<Navigate to="/me" replace />} />
        <Route path="/me/reminders" element={<RemindersPage />} />
      </Route>

      <Route path="/" element={<Navigate to="/home" replace />} />
      <Route path="*" element={<NotFoundPage />} />
    </Routes>
  );
}
