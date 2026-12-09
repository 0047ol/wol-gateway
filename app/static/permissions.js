/* Capability UI mirrors server checks. It never grants access by itself. */
(() => {
  const source = document.getElementById('wol-access');
  if (!source) return;
  let access = JSON.parse(source.textContent);
  const can = key => Boolean(access.enabled && (access.role === 'admin' || key.split('|').some(value => access.permissions.includes(value))));
  // These rules also cover newly appended rows, without changing their business-state flags.
  const selectorRules = {
    gateway_view: '#gateway-list-card,.gateway-metrics .metric:has(#count-online,#count-offline,#count-unbound)',
    device_view: '.gateway-metrics .metric:has(#count-devices),.badge.device-count,#gateway-table [data-icon-label="子设备"],#gateway-table a[href$="/devices"]',
    gateway_logs_view: '#gateway-table [data-icon-label="日志"],#gateway-table a[href$="/logs"]',
    account_edit: '#account-password-trigger,#account-password-form [type=submit]',
    downloads_view: '#downloads-trigger',
    gateway_add: '#gateway-add-trigger,#add-gateway [type=submit]',
    'gateway_edit|gateway_ota|gateway_ota_auto': '#gateway-table [data-icon-label="编辑"]',
    gateway_edit: '#edit-selected-gateways,.gateway-editor .gateway-editor-section:not(.gateway-ota-section,.gateway-owner-section),.gateway-config-actions',
    'gateway_ota|gateway_ota_auto': '.gateway-ota-section',
    gateway_ota: '#ota-selected-gateways,.gateway-update-check,.gateway-ota-controls,.gateway-ota-section>p.field-note:first-of-type,[data-ota-progress],[data-ota-status]',
    gateway_ota_auto: '.gateway-auto-update,[data-ota-auto-status]',
    gateway_delete: '#delete-selected-gateways,#gateway-table [data-icon-label="删除"],#gateway-table [data-icon-label="撤销删除"]',
    pairing_renew: '#gateway-table [data-icon-label="重新生成"]',
    gateway_transfer: '#gateway-table [data-icon-label="转移网关"]',
    gateway_logs_clear: '[onclick^="clearLogs("]',
    device_add: '#device-add-trigger,#manual-add-submit,#scan-add,#scan-selection-count,#scan-table [data-sort-key="device_name"],#scan-table td:has(.device-name),#scan-table thead th:first-child,#scan-table tbody tr:not(.scan-empty) td:first-child:has(input)',
    device_scan: '#device-scan-trigger',
    device_edit: '[onclick^="editDevice("],#device-editor-save',
    device_power: '[id^="device-power-"]:not([data-action="setup"],[data-action="link"]),#power-selected-devices,#power-shutdown',
    device_service: '[id^="device-power-"]:is([data-action="setup"],[data-action="link"]),#device-editor-unlink,#unlink-selected-devices,#power-link,#power-download',
    device_share: '[id^="device-share-"][onclick],#share-selected-devices',
    device_delete: '[onclick^="deleteDevice("],#delete-selected-devices',
    'device_power|device_share|device_service|device_delete': '#device-table tr>:first-child:has(input[type=checkbox])',
    'gateway_delete|gateway_edit|gateway_ota': '#gateway-table tr>:first-child:has(input[type=checkbox])'
  };
  const styles = document.createElement('style');
  document.head.append(styles);
  const rules = Object.entries(selectorRules).map(([key, selectors]) => [key, `${selectors},[data-permission="${key}"]`]);

  function apply() {
    const denied = rules.filter(([key]) => !can(key)).map(([, selectors]) => selectors);
    const css = denied.length ? `${denied.join(',')} { display: none !important; }` : '';
    if (styles.textContent !== css) styles.textContent = css;
    for (const [id, key] of [['account-password-trigger', 'account_edit'], ['downloads-trigger', 'downloads_view']]) {
      const node = document.getElementById(id);
      if (node) node.hidden = !can(key);
    }
  }
  document.addEventListener('click', event => {
    if (rules.some(([key, selectors]) => !can(key) && event.target.closest(selectors))) {
      event.preventDefault();
      event.stopImmediatePropagation();
    }
  }, true);
  const pagePermission = () => /\/gateway\/[^/]+\/scan$/.test(location.pathname) ? 'device_scan' : /\/gateway\/[^/]+\/devices$/.test(location.pathname) ? 'device_view' : /\/gateway\/[^/]+\/logs$/.test(location.pathname) ? 'gateway_logs_view' : '';

  function update(value) {
    const changed = JSON.stringify(access.permissions) !== JSON.stringify(value.permissions) || access.enabled !== value.enabled;
    access = value;
    apply();
    if (changed) {
      if (!can('downloads_view')) window.closeDialog?.('downloads-dialog');
      window.WolPage?.invalidate();
      const key = pagePermission();
      if (key && !can(key)) void window.WolPage?.navigate('/', {
        fresh: true
      });
      document.dispatchEvent(new CustomEvent('wol:permissions-changed'));
      for (const dialog of document.querySelectorAll('dialog[open]')) {
        if (dialog.classList.contains('gateway-editor') && dialog.querySelector('[data-ota-gateway]')) {
          if (!can('gateway_edit|gateway_ota|gateway_ota_auto')) window.closeDialog?.(dialog.id);
          continue;
        }
        const required = dialog.dataset.dialogPermission;
        if (required && !can(required)) window.closeDialog?.(dialog.id);
      }
    }
  }
  window.WolPermissions = {
    can,
    apply,
    update
  };
  document.addEventListener('wol:page-loaded', apply);
  document.addEventListener('DOMContentLoaded', apply);
  apply();
})();
