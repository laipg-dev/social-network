import assert from 'node:assert/strict'
import test from 'node:test'
import { nextProfilePostsPage, profilePostsQueryKey } from '../src/features/users/hooks/profilePostsQuery.ts'

test('profile post query keys are scoped by profile owner and page', () => {
  assert.deepEqual(profilePostsQueryKey('user-a', 1), ['profile-posts', 'user-a', 1])
  assert.notDeepEqual(profilePostsQueryKey('user-a', 1), profilePostsQueryKey('user-b', 1))
  assert.notDeepEqual(profilePostsQueryKey('user-a', 1), profilePostsQueryKey('user-a', 2))
})

test('profile post pagination stops at the last page', () => {
  assert.equal(nextProfilePostsPage({ page: 1, totalPages: 3 }), 2)
  assert.equal(nextProfilePostsPage({ page: 3, totalPages: 3 }), undefined)
  assert.equal(nextProfilePostsPage({ page: 1, totalPages: 0 }), undefined)
})
