export type NavigationMode = 'trackball' | 'mustelem' | 'prepomax';
export type NavigationAction = 'idle' | 'pan' | 'rotate' | 'zoom';

export interface NavigationCallbacks {
  readonly pan: (dx: number, dy: number) => void;
  readonly rotate: (dx: number, dy: number) => void;
  readonly zoom: (factor: number) => void;
  readonly contextMenu: (clientX: number, clientY: number) => void;
}

export interface PointerLike {
  readonly pointerId: number;
  readonly button: number;
  readonly buttons: number;
  readonly clientX: number;
  readonly clientY: number;
}

const CLICK_SLOP_PX = 5;

/**
 * Deterministic viewport pointer navigation controller.
 * Supports Standard Trackball and Mustelem/CATIA mouse chords (middle pan, middle+left/right rotate,
 * release side button to drag-zoom, clean right-click context menu coexistence, and leak-free capture cleanup).
 */
export class ViewportNavigationController {
  #mode: NavigationMode = 'trackball';
  #action: NavigationAction = 'idle';
  #middleDown = false;
  #leftDown = false;
  #rightDown = false;
  #chordUsed = false;
  #rightDownPos: { x: number; y: number } | null = null;
  #rightMoved = false;
  #lastX = 0;
  #lastY = 0;
  #activePointerId: number | null = null;
  readonly #callbacks: NavigationCallbacks;

  public constructor(callbacks: NavigationCallbacks) {
    this.#callbacks = callbacks;
  }

  public get mode(): NavigationMode { return this.#mode; }
  public set mode(value: NavigationMode) {
    if (this.#mode !== value) {
      this.reset();
      this.#mode = value;
    }
  }

  public get action(): NavigationAction { return this.#action; }
  public get isInteracting(): boolean { return this.#action !== 'idle' || this.#chordUsed; }
  public get activePointerId(): number | null { return this.#activePointerId; }

  public reset(): void {
    this.#action = 'idle';
    this.#middleDown = false;
    this.#leftDown = false;
    this.#rightDown = false;
    this.#chordUsed = false;
    this.#rightDownPos = null;
    this.#rightMoved = false;
    this.#activePointerId = null;
  }

  /**
   * Returns true if this controller consumed the pointer event (caller should preventDefault & stopImmediatePropagation).
   */
  public onPointerDown(event: PointerLike): boolean {
    if (event.button === 2) {
      this.#rightDown = true;
      this.#rightDownPos = { x: event.clientX, y: event.clientY };
      this.#rightMoved = false;
    }
    if (event.button === 1) this.#middleDown = true;
    if (event.button === 0) this.#leftDown = true;
    this.#lastX = event.clientX;
    this.#lastY = event.clientY;

    if (this.#mode === 'trackball') {
      if (event.button === 2) {
        this.#activePointerId = event.pointerId;
        return true; // Suppress VTK right-drag until we know whether it's a click or drag-zoom
      }
      return false;
    }

    // Mustelem / CATIA chord state machine:
    // - Middle alone: pan
    // - Middle + (Left or Right), in either press order: rotate
    if (this.#middleDown && (this.#leftDown || this.#rightDown)) {
      this.#action = 'rotate';
      this.#chordUsed = true;
      this.#activePointerId = event.pointerId;
      return true;
    }
    if (this.#middleDown) {
      this.#action = 'pan';
      this.#chordUsed = true;
      this.#activePointerId = event.pointerId;
      return true;
    }
    if (event.button === 2) {
      // Hold right button without consuming VTK rotate; waits for either middle-chord or clean right-click menu.
      this.#activePointerId = event.pointerId;
      return true;
    }
    return false;
  }

  public onPointerMove(event: PointerLike): boolean {
    const dx = event.clientX - this.#lastX;
    const dy = event.clientY - this.#lastY;
    this.#lastX = event.clientX;
    this.#lastY = event.clientY;

    if (this.#rightDown && this.#rightDownPos) {
      if (Math.hypot(event.clientX - this.#rightDownPos.x, event.clientY - this.#rightDownPos.y) >= CLICK_SLOP_PX) {
        this.#rightMoved = true;
      }
    }

    if (this.#mode === 'trackball') {
      if (this.#rightDown && this.#rightMoved) {
        this.#action = 'zoom';
        if (dy !== 0) this.#callbacks.zoom(Math.exp(-dy * 0.008));
        return true;
      }
      return this.#rightDown;
    }

    // Reconcile button bitmask for multi-button chords reported during pointermove
    const maskLeft = (event.buttons & 1) !== 0;
    const maskRight = (event.buttons & 2) !== 0;
    const maskMiddle = (event.buttons & 4) !== 0;

    if (this.#chordUsed || maskMiddle) {
      const prevSide = this.#leftDown || this.#rightDown;
      this.#leftDown = maskLeft;
      this.#rightDown = maskRight;
      this.#middleDown = maskMiddle;
      const nowSide = this.#leftDown || this.#rightDown;

      if (this.#middleDown && nowSide) {
        this.#action = 'rotate';
        this.#chordUsed = true;
      } else if (this.#middleDown && prevSide && !nowSide) {
        // Releasing the side button while holding middle arms drag-zoom
        this.#action = 'zoom';
        this.#chordUsed = true;
      } else if (this.#middleDown && this.#action === 'idle') {
        this.#action = 'pan';
        this.#chordUsed = true;
      } else if (!this.#middleDown) {
        this.#action = 'idle';
      }
    }

    if (this.#action === 'pan') {
      if (dx !== 0 || dy !== 0) this.#callbacks.pan(dx, dy);
      return true;
    }
    if (this.#action === 'rotate') {
      if (dx !== 0 || dy !== 0) this.#callbacks.rotate(dx, dy);
      return true;
    }
    if (this.#action === 'zoom') {
      if (dy !== 0) this.#callbacks.zoom(Math.exp(-dy * 0.008));
      return true;
    }
    return this.#rightDown;
  }

  public onPointerUp(event: PointerLike): boolean {
    const wasChord = this.#chordUsed;
    const wasAction = this.#action;
    const wasRightClick = event.button === 2 && this.#rightDown && !this.#rightMoved && !wasChord;

    if (event.button === 0) this.#leftDown = false;
    if (event.button === 1) this.#middleDown = false;
    if (event.button === 2) {
      this.#rightDown = false;
      this.#rightDownPos = null;
      this.#rightMoved = false;
    }

    if (this.#mode === 'trackball') {
      const consumed = event.button === 2 || wasAction === 'zoom';
      if (!this.#rightDown) {
        this.#action = 'idle';
        this.#activePointerId = null;
      }
      if (wasRightClick) this.#callbacks.contextMenu(event.clientX, event.clientY);
      return consumed;
    }

    if (this.#middleDown) {
      if (this.#leftDown || this.#rightDown) {
        this.#action = 'rotate';
      } else if (event.button === 0 || event.button === 2) {
        // Released side button while keeping wheel held -> transition to drag zoom
        this.#action = 'zoom';
      }
      return true;
    }

    // Middle is up: stop active motion immediately
    this.#action = 'idle';
    if (!this.#leftDown && !this.#rightDown) {
      this.#chordUsed = false;
      this.#activePointerId = null;
    }
    if (wasRightClick) {
      this.#callbacks.contextMenu(event.clientX, event.clientY);
      return true;
    }
    return wasChord || wasAction !== 'idle' || event.button === 1 || event.button === 2;
  }

  public onWheel(deltaY: number): boolean {
    if ((this.#mode !== 'mustelem' && this.#mode !== 'prepomax') || !Number.isFinite(deltaY) || deltaY === 0) return false;
    const factor = deltaY < 0 ? 1.12 : 1 / 1.12;
    this.#callbacks.zoom(factor);
    return true;
  }
}
