import { describe, expect, it, vi } from 'vitest';
import { ViewportNavigationController } from './viewportNavigation';

describe('ViewportNavigationController (Mustelem/CATIA & Trackball)', () => {
  function setup(mode: 'trackball' | 'mustelem' | 'prepomax' = 'mustelem') {
    const pan = vi.fn();
    const rotate = vi.fn();
    const zoom = vi.fn();
    const contextMenu = vi.fn();
    const nav = new ViewportNavigationController({ pan, rotate, zoom, contextMenu });
    nav.mode = mode;
    return { nav, pan, rotate, zoom, contextMenu };
  }

  it('pans on middle drag, rotates on middle+left, and zooms after releasing left', () => {
    const { nav, pan, rotate, zoom, contextMenu } = setup('mustelem');

    expect(nav.onPointerDown({ pointerId: 1, button: 1, buttons: 4, clientX: 100, clientY: 100 })).toBe(true);
    expect(nav.action).toBe('pan');
    expect(nav.onPointerMove({ pointerId: 1, button: -1, buttons: 4, clientX: 120, clientY: 110 })).toBe(true);
    expect(pan).toHaveBeenCalledWith(20, 10);

    // Press left while holding middle -> rotate
    expect(nav.onPointerDown({ pointerId: 1, button: 0, buttons: 5, clientX: 120, clientY: 110 })).toBe(true);
    expect(nav.action).toBe('rotate');
    expect(nav.onPointerMove({ pointerId: 1, button: -1, buttons: 5, clientX: 145, clientY: 95 })).toBe(true);
    expect(rotate).toHaveBeenCalledWith(25, -15);

    // Release left while holding middle -> drag zoom
    expect(nav.onPointerUp({ pointerId: 1, button: 0, buttons: 4, clientX: 145, clientY: 95 })).toBe(true);
    expect(nav.action).toBe('zoom');
    expect(nav.onPointerMove({ pointerId: 1, button: -1, buttons: 4, clientX: 145, clientY: 75 })).toBe(true);
    expect(zoom).toHaveBeenCalledTimes(1);
    expect(zoom.mock.calls[0]![0]).toBeGreaterThan(1);

    // Release middle -> idle, no context menu
    expect(nav.onPointerUp({ pointerId: 1, button: 1, buttons: 0, clientX: 145, clientY: 75 })).toBe(true);
    expect(nav.action).toBe('idle');
    expect(nav.isInteracting).toBe(false);
    expect(contextMenu).not.toHaveBeenCalled();
  });

  it('supports right-first chord without opening a context menu, and preserves ordinary right-click', () => {
    const { nav, rotate, contextMenu } = setup('mustelem');

    // Right down -> middle down -> rotate -> release both: zero context menu!
    expect(nav.onPointerDown({ pointerId: 2, button: 2, buttons: 2, clientX: 200, clientY: 200 })).toBe(true);
    expect(nav.onPointerDown({ pointerId: 2, button: 1, buttons: 6, clientX: 200, clientY: 200 })).toBe(true);
    expect(nav.action).toBe('rotate');
    nav.onPointerMove({ pointerId: 2, button: -1, buttons: 6, clientX: 220, clientY: 210 });
    expect(rotate).toHaveBeenCalledWith(20, 10);
    nav.onPointerUp({ pointerId: 2, button: 1, buttons: 2, clientX: 220, clientY: 210 });
    expect(nav.action).toBe('idle');
    nav.onPointerUp({ pointerId: 2, button: 2, buttons: 0, clientX: 220, clientY: 210 });
    expect(contextMenu).not.toHaveBeenCalled();

    // Ordinary right-click without drag opens context menu cleanly
    nav.onPointerDown({ pointerId: 3, button: 2, buttons: 2, clientX: 300, clientY: 250 });
    nav.onPointerUp({ pointerId: 3, button: 2, buttons: 0, clientX: 301, clientY: 251 });
    expect(contextMenu).toHaveBeenCalledWith(301, 251);
  });

  it('resets cleanly on pointer cancellation or focus loss without stuck drags', () => {
    const { nav } = setup('mustelem');
    nav.onPointerDown({ pointerId: 7, button: 1, buttons: 4, clientX: 50, clientY: 50 });
    expect(nav.isInteracting).toBe(true);
    nav.reset();
    expect(nav.action).toBe('idle');
    expect(nav.isInteracting).toBe(false);
    expect(nav.activePointerId).toBeNull();
  });

  it('keeps clean right-click context menu working in Standard trackball mode', () => {
    const { nav, zoom, contextMenu } = setup('trackball');
    nav.onPointerDown({ pointerId: 4, button: 2, buttons: 2, clientX: 150, clientY: 160 });
    nav.onPointerUp({ pointerId: 4, button: 2, buttons: 0, clientX: 151, clientY: 160 });
    expect(contextMenu).toHaveBeenCalledWith(151, 160);
    expect(zoom).not.toHaveBeenCalled();

    // Right drag zooms without opening context menu
    nav.onPointerDown({ pointerId: 5, button: 2, buttons: 2, clientX: 150, clientY: 160 });
    nav.onPointerMove({ pointerId: 5, button: -1, buttons: 2, clientX: 150, clientY: 130 });
    nav.onPointerUp({ pointerId: 5, button: 2, buttons: 0, clientX: 150, clientY: 130 });
    expect(zoom).toHaveBeenCalledTimes(1);
    expect(contextMenu).toHaveBeenCalledTimes(1);
  });
});
