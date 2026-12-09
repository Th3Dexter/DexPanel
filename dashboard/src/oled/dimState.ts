/** Whether OLED protection has dimmed the screen (read by things that should rest meanwhile). */
let dimmed = false;

export const isDimmed = (): boolean => dimmed;

export function setDimmed(v: boolean): void {
  dimmed = v;
}
