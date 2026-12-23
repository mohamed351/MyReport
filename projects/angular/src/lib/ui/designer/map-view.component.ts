import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import type { ReportElement } from '../../model/types';
import { layoutMap, type MapPoint } from '../../engine/map';

/**
 * A street map: tiles from the map's tile server, markers and labels on top, the credit in the corner.
 * In the designer the map is a light placeholder (no tiles), so editing never waits for the network.
 */
@Component({
  selector: 'rpt-map-view',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let m = layout();
    @let s = el().style;
    @let r = radius();
    <div class="rpt-map" [class.design]="design()">
      @if (!design()) {
        @for (t of m.tiles; track t.url + t.left + t.top) {
          <img [src]="t.url" alt="" draggable="false" [style.left.px]="t.left" [style.top.px]="t.top" [style.width.px]="t.size" [style.height.px]="t.size" />
        }
      }
      @for (k of m.markers; track $index) {
        <span class="mk" [style.left.px]="k.x - r" [style.top.px]="k.y - r" [style.width.px]="2 * r" [style.height.px]="2 * r" [style.background]="el().map!.markerColor"></span>
        @if (k.label) {
          <span class="mkl" [style.left.px]="k.x + r + 3" [style.top.px]="k.y - s.fontSize * 0.65" [style.font-size.px]="s.fontSize" [style.font-family]="s.fontFamily" [style.color]="s.color">{{ k.label }}</span>
        }
      }
      @if (credit(); as c) {
        <span class="attr">{{ c }}</span>
      }
    </div>
  `,
  styles: `
    .rpt-map { position: absolute; inset: 0; overflow: hidden; background: #e9eef2; }
    .rpt-map.design { background-image: linear-gradient(#d2dae2 1px, transparent 1px), linear-gradient(90deg, #d2dae2 1px, transparent 1px); background-size: 32px 32px; }
    img { position: absolute; max-width: none; user-select: none; }
    .mk { position: absolute; border-radius: 50%; border: 2px solid #fff; box-shadow: 0 1px 3px rgba(0,0,0,.45); box-sizing: border-box; }
    .mkl { position: absolute; white-space: nowrap; line-height: 1.2; text-shadow: 0 0 2px #fff, 0 0 2px #fff, 0 0 3px #fff; }
    .attr { position: absolute; right: 0; bottom: 0; background: rgba(255,255,255,.8); color: #333; font: 9px Arial, sans-serif; padding: 1px 4px; }
  `,
})
export class MapViewComponent {
  readonly el = input.required<ReportElement>();
  readonly points = input<MapPoint[]>([]);
  readonly height = input<number | undefined>(undefined);
  readonly design = input(false);

  protected readonly radius = computed(() => Math.max(2, (this.el().map?.markerSize ?? 12) / 2));
  protected readonly layout = computed(() => {
    const el = this.el();
    const spec = el.map!;
    const safe = /^https?:\/\//i.test(spec.tileUrl?.trim() || 'https://') ? spec : { ...spec, tileUrl: '' };
    return layoutMap(safe, this.points(), el.w, this.height() ?? el.h);
  });
  protected readonly credit = computed(() => {
    if (!this.design()) return this.el().map?.attribution?.trim() ?? '';
    return this.points().length ? 'Map (tiles appear in the preview)' : 'Map: set the latitude and longitude fields';
  });
}
