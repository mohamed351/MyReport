import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import type { PageBackground, PageSettings, Watermark } from '../../model/types';
import { contentWidth } from '../../model/defaults';
import { ElementBoxComponent } from '../designer/element-box.component';
import { SafeImagePipe } from '../designer/safe-image.pipe';
import { BG_OBJECT_FIT, backgroundBox } from '../../engine/images';
import type { ViewPage } from './render';

/** One printed page: background, watermark, bands and their elements. */
@Component({
  selector: 'rpt-page-view',
  standalone: true,
  imports: [NgTemplateOutlet, ElementBoxComponent, SafeImagePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let p = settings();
    <div class="rpt-page" [class.roll]="p.continuous" [style.width.px]="p.width" [style.height.px]="page().height">
      @if (page().background && bgFront() === false) {
        <ng-container *ngTemplateOutlet="bg" />
      }
      @if (page().watermark && watermark().layer === 'behind') {
        <ng-container *ngTemplateOutlet="wm" />
      }
      @for (b of page().bands; track $index) {
        <div
          style="position: absolute"
          [style.left.px]="p.marginLeft"
          [style.top.px]="b.top"
          [style.width.px]="contentWidth()"
          [style.height.px]="b.height"
          [style.background]="b.background ?? null"
          [style.border-radius.px]="b.background ? (b.backgroundRadius ?? null) : null"
        >
          @for (it of b.items; track it.key) {
            <rpt-element
              [el]="it.el"
              [top]="it.top"
              [height]="it.height"
              [content]="it.content"
              [tableData]="it.tableData"
              [rows]="it.rows"
              [mapPoints]="it.mapPoints"
              [attr.data-key]="it.key"
              [class.find-hit]="highlights().has(it.key)"
              [class.find-active]="active() === it.key"
            />
          }
        </div>
      }
      @if (page().background && bgFront()) {
        <ng-container *ngTemplateOutlet="bg" />
      }
      @if (page().watermark && watermark().layer === 'front') {
        <ng-container *ngTemplateOutlet="wm" />
      }
    </div>

    <ng-template #bg>
      @let b = background();
      @let box = bgBox();
      <!-- A picture marked "not printed" (pre-printed paper) shows on screen only. -->
      <div class="rpt-bg-layer" [class.rpt-noprint]="b.print === false" [style.opacity]="b.opacity ?? 1" [style.z-index]="bgFront() ? 6 : 0">
        <img
          alt=""
          [src]="bgSrc() | safeImage"
          [style.left.px]="box.left"
          [style.top.px]="box.top"
          [style.width.px]="box.w"
          [style.height.px]="box.h"
          [style.object-fit]="fit()"
          [style.transform]="b.rotation ? 'rotate(' + b.rotation + 'deg)' : null"
        />
      </div>
    </ng-template>

    <ng-template #wm>
      @let w = watermark();
      <div class="rpt-watermark" [style.opacity]="w.opacity">
        @if (w.kind === 'image') {
          <img alt="" [src]="(watermarkImage() || w.image) | safeImage" [style.width.%]="w.imageScale" [style.transform]="'rotate(' + w.angle + 'deg)'" />
        } @else {
          <span [style.font-size.px]="w.fontSize" [style.color]="w.color" [style.font-weight]="w.bold ? 700 : 400" [style.transform]="'rotate(' + w.angle + 'deg)'">{{
            watermarkText()
          }}</span>
        }
      </div>
    </ng-template>
  `,
})
export class PageViewComponent {
  readonly page = input.required<ViewPage>();
  readonly settings = input.required<PageSettings>();
  readonly watermark = input.required<Watermark>();
  readonly background = input.required<PageBackground>();
  readonly watermarkText = input('');
  /** The resolved pictures (ViewDocument.backgroundImage / watermarkImage); the raw report values are used when empty. */
  readonly backgroundImage = input('');
  readonly watermarkImage = input('');
  readonly highlights = input<ReadonlySet<string>>(new Set());
  readonly active = input<string | null>(null);

  protected readonly contentWidth = computed(() => contentWidth(this.settings()));
  protected readonly fit = computed(() => BG_OBJECT_FIT[this.background().fit] ?? 'cover');
  protected readonly bgFront = computed(() => this.background().layer === 'front');
  protected readonly bgSrc = computed(() => this.backgroundImage() || this.background().image);
  /** The picture's box, centred on the page, sized so that once rotated it covers (or fits in) the page. */
  protected readonly bgBox = computed(() => {
    const W = this.settings().width;
    const H = this.page().height;
    const { w, h } = backgroundBox(W, H, this.background().rotation ?? 0, this.background().fit);
    return { w, h, left: (W - w) / 2, top: (H - h) / 2 };
  });
}
