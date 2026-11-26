import { Component } from '@angular/core';
import { IonIcon, IonLabel, IonTabBar, IonTabButton, IonTabs } from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { addIcons } from 'ionicons';
import { addCircleOutline, cubeOutline, personOutline } from 'ionicons/icons';

@Component({
  selector: 'app-shipper-tabs',
  standalone: true,
  imports: [IonTabs, IonTabBar, IonTabButton, IonIcon, IonLabel, TranslatePipe],
  template: `
    <ion-tabs>
      <ion-tab-bar slot="bottom">
        <ion-tab-button tab="loads"><ion-icon name="cube-outline" /><ion-label>{{ 'tabs.myLoads' | translate }}</ion-label></ion-tab-button>
        <ion-tab-button tab="post"><ion-icon name="add-circle-outline" /><ion-label>{{ 'tabs.post' | translate }}</ion-label></ion-tab-button>
        <ion-tab-button tab="profile"><ion-icon name="person-outline" /><ion-label>{{ 'tabs.profile' | translate }}</ion-label></ion-tab-button>
      </ion-tab-bar>
    </ion-tabs>
  `,
})
export class ShipperTabs {
  constructor() {
    addIcons({ cubeOutline, addCircleOutline, personOutline });
  }
}
