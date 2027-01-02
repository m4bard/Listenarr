/*
 * Local probe: does the profile watcher of QualityProfileFormModal ever hit a
 * not-yet-initialised const on a path the app can take?
 */
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { mount, flushPromises, config, enableAutoUnmount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'
import { createApp, defineComponent, h } from 'vue'
import * as api from '@/services/api'
import type { QualityProfile } from '@/types'

// Use the real Modal components, not the inline stubs from test-setup
vi.unmock('@/components/feedback')
delete (config.global.components as Record<string, unknown>).Modal
delete (config.global.components as Record<string, unknown>).ModalHeader
delete (config.global.components as Record<string, unknown>).ModalBody

const profile = (id: number, name: string, allowed: string[]): QualityProfile => ({
  id,
  name,
  description: '',
  qualities: ['MP3 320kbps', 'MP3 128kbps', 'MP3 64kbps'].map((quality, priority) => ({
    quality,
    priority,
    allowed: allowed.includes(quality),
  })),
  cutoffQuality: allowed[0],
  preferredFormats: [],
  preferredWords: [],
  mustContain: [],
  mustNotContain: [],
  preferredLanguages: [],
  minimumSeeders: 0,
  minimumScore: 0,
  isDefault: false,
  preferNewerReleases: false,
  maximumAge: 0,
})

const first = profile(1, 'First', ['MP3 320kbps', 'MP3 128kbps'])
const second = profile(2, 'Second', ['MP3 64kbps'])

const errors: string[] = []
const saved = vi.fn(async (_id: number, p: unknown) => p)

const onError = (error: unknown) => {
  errors.push(String(error))
}

const dialog = () => document.body.querySelector('[role="dialog"]')
const checkedQualities = () =>
  Array.from(dialog()?.querySelectorAll('.quality-item') ?? [])
    .filter((item) => item.querySelector<HTMLInputElement>('input[type="checkbox"]')?.checked)
    .map((item) => item.querySelector('.quality-label')?.firstChild?.textContent?.trim() ?? '')
const click = async (selector: string, index = 0) => {
  const element = document.body.querySelectorAll<HTMLElement>(selector)[index]
  expect(element).toBeTruthy()
  element!.click()
  await flushPromises()
}
const buttonByText = async (text: string) => {
  const button = Array.from(dialog()!.querySelectorAll('button')).find(
    (candidate) => candidate.textContent?.trim() === text,
  )
  expect(button).toBeTruthy()
  button!.click()
  await flushPromises()
}
const edit = (index: number) => click('button[title="Edit Profile"]', index)
const close = () => click('[role="dialog"] button[aria-label*="lose"], [role="dialog"] .close-btn')

const expectLoaded = (name: string, qualities: string[]) => {
  expect(document.body.querySelector<HTMLInputElement>('[role="dialog"] #name')?.value).toBe(name)
  expect(checkedQualities()).toEqual(qualities)
}

const exerciseEveryOpenSequence = async (openAdd: () => Promise<void>) => {
  // first open of the session is an edit
  await edit(0)
  expectLoaded('First', ['MP3 320 kbps', 'MP3 128 kbps'])
  await close()
  expect(dialog()).toBeNull()
  // same profile again
  await edit(0)
  expectLoaded('First', ['MP3 320 kbps', 'MP3 128 kbps'])
  await close()
  // another profile
  await edit(1)
  expectLoaded('Second', ['MP3 64 kbps'])
  await close()
  // add, cancel, edit
  await openAdd()
  expect(checkedQualities()).toEqual([])
  await close()
  await edit(0)
  expectLoaded('First', ['MP3 320 kbps', 'MP3 128 kbps'])
  // saving an untouched edit is accepted and keeps the qualities
  await buttonByText('Save')
  expect(saved).toHaveBeenCalledTimes(1)
  const sent = saved.mock.calls[0]![1] as QualityProfile
  expect(sent.qualities.filter((q) => q.allowed).map((q) => q.quality)).toEqual([
    'MP3 320kbps',
    'MP3 128kbps',
  ])
  // and an edit after the save still loads
  await edit(1)
  expectLoaded('Second', ['MP3 64 kbps'])
  expect(errors).toEqual([])
}

enableAutoUnmount(afterEach)
// A mount that throws leaves its teleported dialog behind, which the next test would read
afterEach(() => {
  document.body.innerHTML = ''
})

describe('profile modal on the paths the app mounts it', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    errors.length = 0
    saved.mockClear()
    const mocked = api as unknown as Record<string, unknown>
    vi.spyOn(mocked as never, 'getQualityProfiles' as never).mockResolvedValue([
      first,
      second,
    ] as never)
    mocked.updateQualityProfile = saved
  })

  it('QualityProfilesTab', async () => {
    expect.hasAssertions()
    const Tab = (await import('@/views/settings/QualityProfilesTab.vue')).default
    const wrapper = mount(Tab, {
      attachTo: document.body,
      global: { config: { errorHandler: onError } },
    })
    await flushPromises()
    await exerciseEveryOpenSequence(async () => {
      ;(wrapper.vm as unknown as { openAddProfile: () => void }).openAddProfile()
      await flushPromises()
    })
  })

  it('RouterView > SettingsView > QualityProfilesTab', async () => {
    expect.hasAssertions()
    const SettingsView = (await import('@/views/SettingsView.vue')).default
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [{ path: '/settings', component: SettingsView }],
    })
    await router.push('/settings#quality-profiles')
    await router.isReady()
    mount(defineComponent({ render: () => h(RouterView) }), {
      attachTo: document.body,
      global: { plugins: [router], config: { errorHandler: onError } },
    })
    await flushPromises()
    await exerciseEveryOpenSequence(async () => {
      const add = Array.from(document.body.querySelectorAll('button')).find((b) =>
        /add.*profile/i.test(`${b.textContent} ${b.title} ${b.getAttribute('aria-label')}`),
      )
      expect(add).toBeTruthy()
      add!.click()
      await flushPromises()
    })
  })
})

describe('positive control: a mount the app never does', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    errors.length = 0
  })

  const loadModal = async () =>
    (await import('@/components/settings/QualityProfileFormModal.vue')).default
  const tdz = "ReferenceError: Cannot access 'initializeQualitiesFromProfile' before initialization"

  it('mounted with the profile already set, the modal hits the ReferenceError', async () => {
    const Modal = await loadModal()
    expect(() => mount(Modal, { props: { visible: true, profile: first } })).toThrow(
      "Cannot access 'initializeQualitiesFromProfile' before initialization",
    )
  })

  it('with the error handled as a running app handles it, no quality is shown', async () => {
    const Modal = await loadModal()
    const host = document.createElement('div')
    document.body.appendChild(host)
    const app = createApp(Modal, { visible: true, profile: first })
    app.config.errorHandler = onError
    app.mount(host)
    await flushPromises()
    expect(errors).toEqual([tdz])
    expect(document.body.querySelector<HTMLInputElement>('[role="dialog"] #name')?.value).toBe(
      'First',
    )
    expect(checkedQualities()).toEqual([])
    app.unmount()
    host.remove()
  })

  it('mounted with null and then given the profile, as the tab does, it loads', async () => {
    const Modal = (await import('@/components/settings/QualityProfileFormModal.vue')).default
    const wrapper = mount(Modal, {
      attachTo: document.body,
      props: { visible: false, profile: null },
      global: { config: { errorHandler: onError } },
    })
    await wrapper.setProps({ visible: true, profile: first })
    await flushPromises()
    expectLoaded('First', ['MP3 320 kbps', 'MP3 128 kbps'])
    expect(errors).toEqual([])
  })
})
