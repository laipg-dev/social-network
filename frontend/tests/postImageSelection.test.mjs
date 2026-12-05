import test from 'node:test'
import assert from 'node:assert/strict'
import { File } from 'node:buffer'
import { appendImagesWithinLimit, filterSupportedImages, MAX_POST_IMAGE_SIZE, removeImageAt } from '../src/features/posts/imageSelection.ts'
import { buildCreatePostFormData } from '../src/features/posts/createPostFormData.ts'
import { canRenewMediaUrl, createPostGalleryLayout, getPostGalleryItemClass, resolveUrlAgainstBase } from '../src/features/posts/mediaPresentation.ts'

test('adds images across repeated file selections without replacing earlier selections', () => {
  const first = appendImagesWithinLimit([], ['a.png', 'b.png'], 5)
  const second = appendImagesWithinLimit(first.images, ['c.png'], 5)
  const third = appendImagesWithinLimit(second.images, ['d.png', 'e.png'], 5)

  assert.deepEqual(third.images, ['a.png', 'b.png', 'c.png', 'd.png', 'e.png'])
  assert.equal(third.rejectedCount, 0)
})

test('caps selections at five and reports how many incoming files were rejected', () => {
  const current = ['a.png', 'b.png', 'c.png']
  const result = appendImagesWithinLimit(current, ['d.png', 'e.png', 'f.png'], 5)

  assert.deepEqual(result.images, ['a.png', 'b.png', 'c.png', 'd.png', 'e.png'])
  assert.equal(result.rejectedCount, 1)
})

test('removes only the selected preview item', () => {
  assert.deepEqual(removeImageAt(['a.png', 'b.png', 'c.png'], 1), ['a.png', 'c.png'])
})

test('accepts only backend-supported matching image type and extension within 10 MB', () => {
  const files = [
    { name: 'photo.jpg', type: 'image/jpeg', size: 100 },
    { name: 'photo.png', type: 'image/png', size: 100 },
    { name: 'mismatch.jpg', type: 'image/png', size: 100 },
    { name: 'large.webp', type: 'image/webp', size: MAX_POST_IMAGE_SIZE + 1 },
    { name: 'empty.gif', type: 'image/gif', size: 0 },
  ]
  const result = filterSupportedImages(files)

  assert.deepEqual(result.images, files.slice(0, 2))
  assert.equal(result.rejectedCount, 3)
})

test('submits every selected image under the backend Images field', () => {
  const files = [
    new File(['a'], 'a.png', { type: 'image/png' }),
    new File(['b'], 'b.png', { type: 'image/png' }),
    new File(['c'], 'c.png', { type: 'image/png' }),
  ]
  const form = buildCreatePostFormData('caption', 'PUBLIC', files)

  assert.equal(form.get('Content'), 'caption')
  assert.equal(form.get('Visibility'), 'PUBLIC')
  assert.deepEqual(form.getAll('Images').map(file => file.name), ['a.png', 'b.png', 'c.png'])
})

test('resolves relative media paths against the API base URL including its scheme and port', () => {
  assert.equal(
    resolveUrlAgainstBase('/api/media/posts/object?expires=123&token=abc', 'https://api.example.test:5443/v1'),
    'https://api.example.test:5443/api/media/posts/object?expires=123&token=abc',
  )
  assert.equal(
    resolveUrlAgainstBase('https://cdn.example.test/image.png', 'https://api.example.test:5443'),
    'https://cdn.example.test/image.png',
  )
})

test('gallery layout includes positions for one through five images without stretching aspect ratios', () => {
  for (let count = 1; count <= 5; count++) {
    const media = Array.from({ length: count }, (_, index) => ({ id: `media-${index}` }))
    const layout = createPostGalleryLayout(media)
    assert.equal(layout.length, count)
    assert.deepEqual(layout.map(item => item.item), media)
    assert.ok(layout.every(item => item.className.includes('aspect-[')))
  }
  assert.ok(getPostGalleryItemClass(1, 0).includes('col-span-2'))
  assert.ok(getPostGalleryItemClass(3, 2).includes('col-span-2'))
  assert.ok(getPostGalleryItemClass(5, 4).includes('col-span-2'))
})

test('signed URL renewal is allowed only once per media item after repeated image failures', () => {
  assert.equal(canRenewMediaUrl('media-1', null), true)
  assert.equal(canRenewMediaUrl('media-1', 'media-1'), false)
  assert.equal(canRenewMediaUrl('media-2', 'media-1'), true)
})
