import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../../core/api.service';
import { PaymentMethod, PaymentType, paymentTypes } from '../../core/payment.models';
import { AppIconComponent } from '../../shared/app-icon/app-icon.component';

const filters = [
  { id: 'all', label: 'Todas' },
  { id: 'active', label: 'Ativas' },
  { id: 'pending', label: 'Pendentes' },
] as const;

const sections = [
  { id: 'settings', label: 'Configurações', icon: 'settings' },
  { id: 'integrations', label: 'Integrações', icon: 'link' },
  { id: 'rules', label: 'Regras de uso', icon: 'sliders-horizontal' },
] as const;

type Filter = typeof filters[number]['id'];
type Section = typeof sections[number]['id'];

@Component({
  selector: 'app-payment-settings',
  imports: [AppIconComponent, FormsModule, NgTemplateOutlet],
  templateUrl: './payment-settings.component.html',
  styleUrl: './payment-settings.component.scss',
})
export class PaymentSettingsComponent {
  private readonly api = inject(ApiService);
  private readonly methods = signal<PaymentMethod[]>([]);
  protected readonly filters = filters;
  protected readonly sections = sections;
  protected readonly filter = signal<Filter>('all');
  protected readonly section = signal<Section>('settings');
  protected readonly editing = signal<PaymentMethod | null>(null);
  protected readonly editingType = computed(() => this.entries().find(entry => entry.tipo === this.editing()?.tipo));
  protected readonly busy = signal(false);
  protected readonly message = signal('');
  protected readonly error = signal('');
  protected readonly loaded = signal(false);
  protected readonly entries = computed(() => paymentTypes.map(type => ({
    ...type,
    saved: this.methods().find(method => method.tipo === type.tipo),
    icon: type.tipo === 'boleto' ? 'barcode' : 'credit-card',
    description: type.tipo === 'pix' ? 'Pagamento instantâneo' : 'Integração com o C6 pendente',
  })));
  protected readonly groups = computed(() => {
    const all = this.entries();
    return { all, active: all.filter(entry => entry.saved?.ativa), pending: all.filter(entry => !entry.saved) };
  });
  protected readonly defaultType = computed(() => this.groups().active[0]?.tipo);

  constructor() { this.load(); }

  protected load(): void {
    this.busy.set(true);
    this.error.set('');
    this.api.listarFormasPagamento().subscribe({
      next: methods => {
        this.methods.set(methods);
        this.selectInitialMethod();
        this.loaded.set(true);
        this.busy.set(false);
      },
      error: () => { this.error.set('Não foi possível carregar as formas de pagamento.'); this.busy.set(false); },
    });
  }

  private selectInitialMethod(): void {
    const type = this.defaultType() ?? this.entries().find(entry => entry.saved)?.tipo ?? 'pix';
    this.edit(type);
  }

  protected edit(type: PaymentType, section: Section = 'settings'): void {
    this.message.set('');
    this.error.set('');
    if (this.editing()?.tipo !== type) this.resetDraft(type);
    this.section.set(section);
  }

  protected add(type: PaymentType, dialog: HTMLDialogElement): void {
    this.filter.set('all');
    this.edit(type);
    dialog.close();
  }

  protected closeMenuOnBlur(menu: HTMLDetailsElement, event: FocusEvent): void {
    if (!(event.relatedTarget instanceof Node) || !menu.contains(event.relatedTarget)) menu.open = false;
  }

  protected cancel(type: PaymentType): void {
    this.message.set('');
    this.error.set('');
    if (this.methods().some(method => method.tipo === type)) {
      this.resetDraft(type);
    } else {
      this.editing.set(null);
      this.selectInitialMethod();
    }
  }

  protected async copyPixKey(key: string): Promise<void> {
    this.message.set('');
    this.error.set('');
    try {
      await navigator.clipboard.writeText(key);
      this.message.set('Chave Pix copiada.');
    } catch {
      this.error.set('Não foi possível copiar a chave Pix.');
    }
  }

  private resetDraft(type: PaymentType): void {
    const saved = this.methods().find(method => method.tipo === type);
    this.editing.set(saved ? { ...saved } : {
      tipo: type,
      ativa: true,
      chavePix: null,
      nomeRecebedor: null,
      cidadeRecebedor: null,
    });
  }

  protected save(method: PaymentMethod): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.message.set('');
    this.error.set('');
    this.api.salvarFormaPagamento(method).subscribe({
      next: saved => {
        this.methods.update(methods => [...methods.filter(m => m.tipo !== saved.tipo), saved]);
        this.editing.set({ ...saved });
        if (this.filter() === 'pending' || (this.filter() === 'active' && !saved.ativa)) {
          this.filter.set('all');
        }
        this.message.set('Forma de pagamento salva.');
        this.busy.set(false);
      },
      error: error => {
        this.error.set(typeof error.error === 'string' ? error.error : 'Não foi possível salvar a forma de pagamento.');
        this.busy.set(false);
      },
    });
  }
}
