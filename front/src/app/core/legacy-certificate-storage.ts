export function removePersistedCertificates(): void {
  try {
    for (let index = localStorage.length - 1; index >= 0; index--) {
      const key = localStorage.key(index);
      if (key?.startsWith('uniflow:certificado:empresa-')) localStorage.removeItem(key);
    }
  } catch {
    // Alguns navegadores bloqueiam o acesso ao armazenamento.
  }
}
