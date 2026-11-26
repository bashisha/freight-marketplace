import { Component } from '@angular/core';
import { IonContent, IonHeader, IonTitle, IonToolbar } from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';

/** Stand-in for screens built in later tasks. */
@Component({
  selector: 'app-placeholder',
  standalone: true,
  imports: [IonHeader, IonToolbar, IonTitle, IonContent, TranslatePipe],
  template: `
    <ion-header><ion-toolbar><ion-title>{{ 'app.name' | translate }}</ion-title></ion-toolbar></ion-header>
    <ion-content class="ion-padding"><p>{{ 'common.comingSoon' | translate }}</p></ion-content>
  `,
})
export class PlaceholderPage {}
