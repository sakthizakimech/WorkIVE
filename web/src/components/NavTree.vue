<script setup lang="ts">
import { ref } from 'vue'
import { useRoute } from 'vue-router'
import type { MenuNode } from '@/api/types'

/** Sidebar navigation built from the tenant's configured menu (GET /me → menu). */
const props = defineProps<{ items: MenuNode[]; collapsed?: boolean; depth?: number }>()
const emit = defineEmits<{ navigate: [] }>()
const route = useRoute()

const isActive = (n: MenuNode) => !!n.route && (n.route === '/' ? route.path === '/' : route.path === n.route || route.path.startsWith(n.route + '/'))
const containsActive = (n: MenuNode): boolean => isActive(n) || n.children.some(containsActive)
const open = ref<Record<string, boolean>>(Object.fromEntries(props.items.filter(containsActive).map(n => [n.key, true])))
const toggle = (k: string) => (open.value[k] = !open.value[k])
</script>

<template>
  <ul class="space-y-0.5">
    <li v-for="n in items" :key="n.key">
      <template v-if="n.children.length">
        <button type="button" class="group flex w-full items-center gap-3 rounded-lg px-3 py-2 text-sm font-medium text-white/70 transition hover:bg-white/10 hover:text-white"
          :class="{ 'justify-center': collapsed }" :aria-expanded="!!open[n.key]" @click="toggle(n.key)">
          <i :class="n.icon" class="text-base" :style="n.accentColor ? { color: n.accentColor } : undefined" />
          <template v-if="!collapsed">
            <span class="flex-1 truncate text-start">{{ n.label }}</span>
            <i class="pi text-xs transition" :class="open[n.key] ? 'pi-chevron-down' : 'pi-chevron-right'" />
          </template>
        </button>
        <div v-if="open[n.key] && !collapsed" class="ms-4 border-s border-white/10 ps-2">
          <NavTree :items="n.children" :depth="(depth ?? 0) + 1" @navigate="emit('navigate')" />
        </div>
      </template>
      <RouterLink v-else-if="n.route" v-tooltip.right="collapsed ? n.label : undefined" :to="n.route"
        class="flex items-center gap-3 rounded-lg px-3 py-2 text-sm transition"
        :class="[isActive(n) ? 'bg-white/15 font-medium text-white' : 'text-white/70 hover:bg-white/10 hover:text-white', { 'justify-center': collapsed }]"
        @click="emit('navigate')">
        <i :class="n.icon" class="text-base" :style="n.accentColor ? { color: n.accentColor } : undefined" />
        <span v-if="!collapsed" class="truncate">{{ n.label }}</span>
      </RouterLink>
    </li>
  </ul>
</template>
