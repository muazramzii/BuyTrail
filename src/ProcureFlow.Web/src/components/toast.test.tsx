import { fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { describe, expect, it, vi } from 'vitest'
import { Dialog } from './dialog'
import { ToastProvider, useToast } from './toast'

function Form({ onClose }: { onClose: () => void }) {
  const toast = useToast()
  return <Dialog open title="Edit" onClose={onClose}><button onClick={() => toast.success('Saved.')}>Save</button><button onClick={() => toast.error('Failed.')}>Fail</button></Dialog>
}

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
