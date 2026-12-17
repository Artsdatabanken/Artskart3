import { Routes } from '@angular/router';
import { HomeComponent } from './pages/home/home.component';
import { artskart2AppRedirect, artskart2LinkRouteGuards } from './shared/guards/artskart2-link.guard';

export const routes: Routes = [
  { path: '', component: HomeComponent, title: 'pageTitle.home', ...artskart2LinkRouteGuards },
  { path: 'app', redirectTo: artskart2AppRedirect },
  {
    path: 'design',
    loadComponent: () => import('./shared/components/design.component/design.component').then(m => m.DesignComponent)
  },
  {
    path: 'mittartskart',
    title: 'pageTitle.mittArtskart',
    loadComponent: () => import('./pages/mitt-artskart/mitt-artskart.component').then(m => m.MittArtskartComponent)
  },
];
