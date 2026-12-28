// @vitest-environment jsdom

import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { MarkdownContent } from '../src/MarkdownContent';

describe('conversation markdown rendering', () => {
  it('renders common markdown and GitHub-flavored lists', () => {
    render(<MarkdownContent text={'## Summary\n\nA **bold** note with `inline code`.\n\n- first\n- second'} />);

    expect(screen.getByRole('heading', { name: 'Summary', level: 2 })).toBeTruthy();
    expect(screen.getByText('bold').tagName).toBe('STRONG');
    expect(screen.getByText('inline code').tagName).toBe('CODE');
    expect(screen.getByText('first')).toBeTruthy();
    expect(screen.getByText('second')).toBeTruthy();
  });

  it('opens links safely and does not render raw HTML from transcript text', () => {
    const { container } = render(<MarkdownContent text={'[Docs](https://example.test) <img src=x onerror=alert(1)>'} />);

    const link = screen.getByRole('link', { name: 'Docs' });
    expect(link.getAttribute('target')).toBe('_blank');
    expect(link.getAttribute('rel')).toBe('noreferrer');
    expect(container.querySelector('img')).toBeNull();
    expect(container.querySelector('[onerror]')).toBeNull();
  });
});
