import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../../core/api.service';
import { C6Configuration, C6Product, PaymentMethod, PaymentType, paymentTypes } from '../../core/payment.models';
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
  private readonly savedC6 = signal<C6Configuration | null>(null);
  protected readonly c6Draft = signal<C6Configuration | null>(null);
  protected readonly c6Product = computed<C6Product | null>(() => {
    const type = this.editing()?.tipo;
    if (!type || type === 'pix') return null;
    return type === 'boleto' ? 'boleto' : 'cartoes';
  });
  protected c6CredentialsRequired(config: C6Configuration): boolean {
    const saved = this.savedC6();
    return !saved?.configurada || config.ambiente !== saved.ambiente || config.clientId.trim() !== saved.clientId;
  }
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
    if (this.editing()?.tipo !== type) this.resetDraft(type);
    this.selectSection(section);
  }

  protected selectSection(section: Section): void {
    this.message.set('');
    this.error.set('');
    this.section.set(section);
    this.setC6Configuration(null);
    if (section === 'integrations') this.loadC6();
  }

  protected loadC6(): void {
    const product = this.c6Product();
    if (!product || this.busy()) return;
    this.error.set('');
    this.busy.set(true);
    this.api.consultarIntegracaoC6(product).subscribe({
      next: config => {
        this.setC6Configuration(config);
        this.busy.set(false);
      },
      error: () => {
        this.error.set('Não foi possível carregar a configuração do C6.');
        this.busy.set(false);
      },
    });
  }

  protected cancelC6(form: HTMLFormElement): void {
    this.message.set('');
    this.error.set('');
    this.setC6Configuration(this.savedC6());
    this.clearC6Files(form);
  }

  private setC6Configuration(config: C6Configuration | null): void {
    this.savedC6.set(config);
    this.c6Draft.set(config && { ...config });
  }

  private clearC6Files(form: HTMLFormElement): void {
    for (const input of form.querySelectorAll<HTMLInputElement>('input[type="file"], input[type="password"]')) {
      input.value = '';
    }
  }

  private saveC6(form: HTMLFormElement): void {
    const product = this.c6Product();
    if (!product || !this.c6Draft() || this.busy()) return;
    this.busy.set(true);
    this.message.set('');
    this.error.set('');
    const data = new FormData(form);
    for (const field of ['certificado', 'chavePrivada']) {
      const file = data.get(field);
      if (file instanceof File && !file.name) data.delete(field);
    }
    this.api.salvarIntegracaoC6(product, data).subscribe({
      next: config => {
        this.setC6Configuration(config);
        this.clearC6Files(form);
        this.message.set('Configuração do C6 salva.');
        this.busy.set(false);
      },
      error: error => {
        this.error.set(typeof error.error === 'string' ? error.error : 'Não foi possível salvar a configuração do C6.');
        this.busy.set(false);
      },
    });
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

  protected save(method: PaymentMethod, form: HTMLFormElement): void {
    if (this.section() === 'integrations') {
      this.saveC6(form);
      return;
    }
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
