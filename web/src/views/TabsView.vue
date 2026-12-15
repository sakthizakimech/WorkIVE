<script setup lang="ts">
import { computed, defineAsyncComponent, type Component } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Tabs from 'primevue/tabs'
import TabList from 'primevue/tablist'
import Tab from 'primevue/tab'
import TabPanels from 'primevue/tabpanels'
import TabPanel from 'primevue/tabpanel'
import PageHeader from '@/components/PageHeader.vue'
import ResourcePage from '@/components/ResourcePage.vue'
import { resources } from '@/resources/registry'

/** Several resources/panels of one area under tabs (e.g. leave types + policies + jobs). Active tab is kept in ?tab=. */
const route = useRoute()
const router = useRouter()
const panels = import.meta.glob('./**/*Panel.vue')
const items = computed(() => (route.meta.tabs ?? []).map((t, i) => ({
  ...t, value: String(i),
  comp: t.component ? defineAsyncComponent(panels[`./${t.component}.vue`] as () => Promise<Component>) : null
})))
const active = computed({ get: () => (route.query.tab as string) ?? '0', set: v => router.replace({ query: { ...route.query, tab: v } }) })
</script>

<template>
  <div>
    <PageHeader :title="$t(route.meta.title ?? '')" />
    <Tabs v-model:value="active" lazy>
      <TabList>
        <Tab v-for="t in items" :key="t.value" :value="t.value">{{ $t(t.label) }}</Tab>
      </TabList>
      <TabPanels class="!px-0">
        <TabPanel v-for="t in items" :key="t.value" :value="t.value">
          <ResourcePage v-if="t.resource" :config="resources[t.resource]" embedded />
          <component :is="t.comp" v-else-if="t.comp" />
        </TabPanel>
      </TabPanels>
    </Tabs>
  </div>
</template>
