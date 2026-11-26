import { Component } from '@angular/core';
import { IonIcon, IonLabel, IonTabBar, IonTabButton, IonTabs } from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { addIcons } from 'ionicons';
import { busOutline, listOutline, personOutline, searchOutline } from 'ionicons/icons';

@Component({
  selector: 'app-carrier-tabs',
  standalone: true,
  imports: [IonTabs, IonTabBar, IonTabButton, IonIcon, IonLabel, TranslatePipe],
  template: `
    <ion-tabs>
      <ion-tab-bar slot="bottom">
        <ion-tab-button tab="find"><ion-icon name="search-outline" /><ion-label>{{ 'tabs.find' | translate }}</ion-label></ion-tab-button>
        <ion-tab-button tab="bids"><ion-icon name="list-outline" /><ion-label>{{ 'tabs.myBids' | translate }}</ion-label></ion-tab-button>
        <ion-tab-button tab="setup"><ion-icon name="bus-outline" /><ion-label>{{ 'tabs.carrier' | translate }}</ion-label></ion-tab-button>
        <ion-tab-button tab="profile"><ion-icon name="person-outline" /><ion-label>{{ 'tabs.profile' | translate }}</ion-label></ion-tab-button>
      </ion-tab-bar>
    </ion-tabs>
  `,
})
export class CarrierTabs {
  constructor() {
    addIcons({ searchOutline, listOutline, busOutline, personOutline });
  }
}
