/**
 * The picture a Converge IFC server keeps of a model (its viewer's turntable strip), shown in the Get and Send dialogs: one frame at a
 * time, turned by the mouse across it.
 */

import { useEffect, useState } from 'react';
import { modelPreview } from './convergeifc';

/** The picture of the server file `fileId` (none while it loads, when the server has none, or for no file). */
export function useModelPreview(fileId: string): string | null {
  const [preview, setPreview] = useState<string | null>(null);
  useEffect(() => {
    setPreview(null);
    if (!fileId) return;
    let live = true;
    // No picture is no error: the dialog shows nothing then.
    modelPreview(fileId).then((image) => { if (live) setPreview(image); }).catch(() => undefined);
    return () => { live = false; };
  }, [fileId]);
  return preview;
}

/** How many frames the server's model picture holds side by side (the viewer turns the model once around for it). */
export const TURN_FRAMES = 24;

/** The frame the mouse at `x` (0 at the left edge, 1 at the right) shows; the first when the mouse is away. */
export const turnFrame = (x: number | null, frames = TURN_FRAMES) => (x == null ? 0 : Math.min(frames - 1, Math.max(0, Math.floor(x * frames))));

/**
 * A model's picture that turns with the mouse over it, as the server's model cards do: one frame of the strip at a time, chosen by
 * the mouse's position across it. A picture that is not a strip (not much wider than tall) is shown whole.
 */
export function TurntablePreview({ src }: { src: string }) {
  const [size, setSize] = useState<{ w: number; h: number } | null>(null);
  const [x, setX] = useState<number | null>(null);
  useEffect(() => {
    setSize(null); setX(null);
    const img = new Image();
    img.onload = () => setSize({ w: img.naturalWidth, h: img.naturalHeight });
    img.src = src;
  }, [src]);
  if (!size || !size.w || !size.h) return null;
  const frames = size.w / size.h > 4 ? TURN_FRAMES : 1;
  const frame = turnFrame(x, frames);
  return (
    <div className="converge-preview" role="img" data-testid="converge-preview"
      style={{
        width: '100%', maxWidth: 480, margin: '8px auto', borderRadius: 4, cursor: frames > 1 ? 'ew-resize' : undefined,
        aspectRatio: `${size.w / frames} / ${size.h}`,
        backgroundImage: `url("${src}")`, backgroundRepeat: 'no-repeat',
        backgroundSize: `${frames * 100}% 100%`,
        backgroundPosition: frames > 1 ? `${(frame / (frames - 1)) * 100}% 0` : '0 0',
      }}
      onMouseMove={frames > 1 ? (e) => { const r = e.currentTarget.getBoundingClientRect(); setX((e.clientX - r.left) / r.width); } : undefined}
      onMouseLeave={() => setX(null)} />
  );
}

