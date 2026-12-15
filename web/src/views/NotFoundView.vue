<template>
  <div class="flex min-h-screen flex-col items-center justify-center gap-4 p-6 text-center">
    <p class="text-6xl font-bold text-primary-600">404</p>
    <h1 class="text-xl font-semibold">{{ $t('common.notFound') }}</h1>
    <p class="text-surface-500">{{ $t('common.notFoundHint') }}</p>
    <RouterLink to="/" class="rounded-lg bg-primary-600 px-4 py-2 text-white hover:bg-primary-700">{{ $t('nav.home') }}</RouterLink>
  </div>
</template>
