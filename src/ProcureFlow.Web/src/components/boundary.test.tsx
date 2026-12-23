import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { Link, MemoryRouter, Route, Routes, useLocation } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { AppBoundary, PageBoundary } from './boundary'

// React logs every error a boundary catches.
beforeEach(() => void vi.spyOn(console, 'error').mockImplementation(() => {}))
afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
})

function Broken(): never {
  throw new TypeError('destroy is not a function')
}

function Layout() {
  const { pathname } = useLocation()
  return <><Link to="/working">Working page</Link><PageBoundary path={pathname}><Routes><Route path="/working" element={<p>Content</p>} /><Route path="*" element={<Broken />} /></Routes></PageBoundary></>
}

describe('an error outside a page', () => {
  const show = (path: string) => render(<MemoryRouter initialEntries={[path]}><AppBoundary><Broken /></AppBoundary></MemoryRouter>)

  it('is explained, with the error text and a way out', () => {
    show('/requisitions')
    expect(screen.getByRole('alert')).toHaveTextContent('This screen stopped working')
    expect(screen.getByText('TypeError: destroy is not a function')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Reload the page' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Back to the dashboard' })).toHaveAttribute('href', '/')
    expect(document.title).toBe('Something went wrong | ProcureFlow')
  })

  it('does not offer the dashboard when that is the broken screen', () => {
    show('/')
    expect(screen.queryByRole('link', { name: 'Back to the dashboard' })).toBeNull()
  })
})

describe('an error inside a page', () => {
  it('keeps the menu, and the next page opens normally', () => {
    render(<MemoryRouter initialEntries={['/broken']}><Layout /></MemoryRouter>)
    expect(screen.getByRole('alert')).toHaveTextContent('The page did not load')
    fireEvent.click(screen.getByRole('link', { name: 'Working page' }))
    expect(screen.getByText('Content')).toBeInTheDocument()
    expect(screen.queryByRole('alert')).toBeNull()
  })
})
