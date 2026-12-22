import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { Dialog } from './dialog'
import { ToastProvider, useToast } from './toast'

afterEach(cleanup)

function Form({ onClose }: { onClose: () => void }) {
  const toast = useToast()
  return <Dialog open title="Edit" onClose={onClose}><button onClick={() => toast.success('Saved.')}>Save</button><button onClick={() => toast.error('Failed.')}>Fail</button></Dialog>
}

function Page() {
  const toast = useToast()
  return <><button onClick={() => toast.info('New request.')}>Notify</button><div data-action-bar>Submit</div></>
}

describe('messages near a form', () => {
  const show = (top: number) => {
    render(<MemoryRouter><ToastProvider><Page /></ToastProvider></MemoryRouter>)
    vi.spyOn(screen.getByText('Submit'), 'getBoundingClientRect').mockReturnValue({ top, bottom: top + 60 } as DOMRect)
    fireEvent.click(screen.getByText('Notify'))
    return screen.getByText('New request.').closest<HTMLElement>('[aria-live]')!.style.marginBottom
  }

  it('sits above the action bar at the bottom of the screen', () => expect(show(window.innerHeight - 60)).toBe('60px'))
  it('stays in the corner when the action bar is further up', () => expect(show(100)).toBe(''))
})

describe('messages over an open dialog', () => {
  it('lets only errors sit on top, and dismissing one keeps the dialog', async () => {
    const close = vi.fn()
    render(<MemoryRouter><ToastProvider><Form onClose={close} /></ToastProvider></MemoryRouter>)
    fireEvent.click(screen.getByText('Save'))
    const region = screen.getByText('Saved.').closest('[aria-live]')!
    expect(region.className).toContain('z-[45]')
    fireEvent.click(screen.getByText('Fail'))
    expect(region.className).toContain('z-[60]')
    await new Promise((resolve) => setTimeout(resolve, 0))
    const dismiss = screen.getAllByRole('button', { name: 'Dismiss message' })[0]!
    fireEvent.pointerDown(dismiss)
    fireEvent.click(dismiss)
    expect(screen.queryByText('Saved.')).toBeNull()
    expect(close).not.toHaveBeenCalled()
  })
})
