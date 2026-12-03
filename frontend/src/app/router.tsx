import { createBrowserRouter } from 'react-router-dom'
import { MainLayout } from '@/layouts/MainLayout'
import { AuthenticatedCallLayout } from '@/layouts/AuthenticatedCallLayout'
import { AuthLayout } from '@/layouts/AuthLayout'
import { MessageLayout } from '@/layouts/MessageLayout'
import { AdminLayout } from '@/layouts/AdminLayout'
import { HomePage } from '@/features/feed/pages/HomePage'
import { NotFoundPage } from '@/components/feedback/NotFoundPage'
import { GuestRoute, ProtectedRoute, ModeratorRoute, AdminRoute, LoginPage, RegisterPage, VerifyEmailPage, PasswordRecoveryPage } from '@/features/auth'
import { ProfilePage, EditProfilePage, ChangePasswordPage, UserDiscoveryPage, PublicProfilePage } from '@/features/users'
import { PostDetailPage } from '@/features/posts'
import { FriendshipsPage } from '@/features/friendships'
import { CommunityDetailPage, CommunityDiscoveryPage, CreateCommunityPage } from '@/features/communities'
import { CommunityRoomPage } from '@/features/rooms'
import { MessagesPage } from '@/features/messaging/pages/MessagesPage'
import { ConversationPage } from '@/features/messaging/pages/ConversationPage'
import { NotificationsPage } from '@/features/notifications/pages/NotificationsPage'
import { ReportQueuePage } from '@/features/moderation/pages/ReportQueuePage'
import { ReportDetailPage } from '@/features/moderation/pages/ReportDetailPage'
import { AdminDashboardPage } from '@/features/admin/pages/AdminDashboardPage'
import { AdminAuditPage } from '@/features/admin/pages/AdminAuditPage'
import { BookmarksPage } from '@/features/bookmarks/BookmarksPage'
import { BlockedUsersPage, UserFollowersPage, UserFollowingPage } from '@/features/users/pages/SocialGraphPages'
import { MyReportDetailPage, MyReportsPage } from '@/features/reports/pages/MyReportsPage'

export const router = createBrowserRouter([
  { element: <AuthenticatedCallLayout />, children: [
    { element: <ProtectedRoute />, children: [{ element: <MainLayout />, children: [
    { path: '/', element: <HomePage /> },
    { path: '/posts/:postId', element: <PostDetailPage /> },
    { path: '/bookmarks', element: <BookmarksPage /> },
    { path: '/friends', element: <FriendshipsPage /> },
    { path: '/communities', element: <CommunityDiscoveryPage /> },
    { path: '/communities/new', element: <CreateCommunityPage /> },
    { path: '/communities/:communityId', element: <CommunityDetailPage /> },
    { path: '/communities/:communityId/rooms/:roomId', element: <CommunityRoomPage /> },
    { path: '/notifications', element: <NotificationsPage /> },
    { path: '/reports', element: <MyReportsPage /> },
    { path: '/reports/:reportId', element: <MyReportDetailPage /> },
    { path: '/search', element: <UserDiscoveryPage /> },
    { path: '/users/:userId', element: <PublicProfilePage /> },
    { path: '/users/:userId/followers', element: <UserFollowersPage /> },
    { path: '/users/:userId/following', element: <UserFollowingPage /> },
    { path: '/profile/blocked', element: <BlockedUsersPage /> },
    { path: '/profile', element: <ProfilePage /> }, { path: '/profile/edit', element: <EditProfilePage /> }, { path: '/profile/password', element: <ChangePasswordPage /> },
    ] }] },
    { element: <ModeratorRoute />, children: [{ element: <MainLayout />, children: [
    { path: '/moderation/reports', element: <ReportQueuePage /> },
    { path: '/moderation/reports/:reportId', element: <ReportDetailPage /> },
    ] }] },
    { path: '/messages', element: <ProtectedRoute />, children: [{ element: <MessageLayout />, children: [{ index: true, element: <MessagesPage /> }, { path: ':conversationId', element: <ConversationPage /> }] }] },
    { path: '/admin', element: <AdminRoute />, children: [{ element: <AdminLayout />, children: [
      { index: true, element: <AdminDashboardPage /> },
      { path: 'audit', element: <AdminAuditPage /> },
    ] }] },
  ] },
  { path: '/auth', element: <AuthLayout />, children: [{ element: <GuestRoute />, children: [{ path: 'login', element: <LoginPage /> }, { path: 'register', element: <RegisterPage /> }, { path: 'verify-email', element: <VerifyEmailPage /> }] }] },
  { path: '/reset-password', element: <AuthLayout />, children: [{ element: <GuestRoute />, children: [{ index: true, element: <PasswordRecoveryPage /> }] }] },
  { path: '*', element: <NotFoundPage /> },
])

