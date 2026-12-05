import type { MouseEvent } from 'react';

/** A dialog's backdrop closes it when the press is on the backdrop itself, not inside the dialog (as Lapin's own do). */
export const backdropClose = (close: () => void) => (e: MouseEvent<HTMLElement>) => { if (e.target === e.currentTarget) close(); };
