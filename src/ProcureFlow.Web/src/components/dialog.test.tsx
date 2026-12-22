import { fireEvent, render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { ConfirmDialog } from './dialog'

describe('ConfirmDialog', () => {
  it('asks for a long enough reason before it confirms', () => {
    const confirm = vi.fn()
    render(<ConfirmDialog open title="Reject?" action="Reject" reason="required" minimum={5} onClose={() => {}} onConfirm={confirm} />)
    const box = screen.getByRole('textbox')
    fireEvent.change(box, { target: { value: ' no ' } })
    fireEvent.click(screen.getByRole('button', { name: 'Reject' }))
    expect(confirm).not.toHaveBeenCalled()
    expect(screen.getByText('Give a reason of at least 5 characters.')).toBeTruthy()
    fireEvent.change(box, { target: { value: '  Too expensive ' } })
    fireEvent.click(screen.getByRole('button', { name: 'Reject' }))
    expect(confirm).toHaveBeenCalledWith('Too expensive')
  })

  it('closes with Escape', () => {
    const close = vi.fn()
    render(<ConfirmDialog open title="Post?" action="Post" onClose={close} onConfirm={() => {}} />)
    fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape' })
    expect(close).toHaveBeenCalled()
  })
})
